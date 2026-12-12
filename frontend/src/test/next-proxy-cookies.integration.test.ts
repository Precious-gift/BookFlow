// @vitest-environment node
import { describe, it, expect, beforeAll, afterAll } from 'vitest';
import http from 'node:http';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { createRequire } from 'node:module';

const require = createRequire(import.meta.url);
const next = require('next');

type NextServer = ReturnType<typeof next>;

describe('Next.js API Proxy Rewrites & Multiple Set-Cookie Forwarding (T-12 POC)', () => {
  let mockBackend: http.Server;
  let backendPort: number;
  let app: NextServer;
  let nextServer: http.Server;
  let nextPort: number;

  const originalBackendUrl = process.env.BACKEND_URL;

  beforeAll(async () => {
    // 1. Start deterministic Mock Backend
    mockBackend = http.createServer((req, res) => {
      if (req.url === '/api/v1/availability') {
        const tag = '"0x000000000000000A"';
        const version = req.headers['if-match'];
        const status = req.method === 'GET' || version === tag ? 200 : version ? 412 : 428;
        res.writeHead(status, { ETag: tag, 'Content-Type': 'application/json' });
        res.end(JSON.stringify({ csrf: req.headers['x-xsrf-token'], version }));
        return;
      }
      if (req.url?.startsWith('/api/v1/diagnostics/multi-cookie')) {
        // Issue 3 distinct Set-Cookie headers with individual attributes
        res.setHeader('Set-Cookie', [
          '.AspNetCore.Identity.Application=AuthSessionValue123; path=/; samesite=lax; httponly',
          'XSRF-TOKEN=AntiforgeryTokenValue456; path=/; samesite=lax',
          '.AspNetCore.Antiforgery.Token=SecureCookie789; expires=Wed, 21 Oct 2027 00:00:00 GMT; path=/; samesite=lax; httponly; secure'
        ]);
        res.setHeader('Content-Type', 'application/json');
        res.writeHead(200);
        res.end(JSON.stringify({
          success: true,
          method: req.method,
          url: req.url,
          receivedCookieHeader: req.headers['cookie'] || null,
          receivedXForwardedHost: req.headers['x-forwarded-host'] || null,
          receivedXForwardedProto: req.headers['x-forwarded-proto'] || null,
        }));
        return;
      }

      if (req.url?.startsWith('/api/v1/echo-method')) {
        res.setHeader('Content-Type', 'application/json');
        res.writeHead(200);
        res.end(JSON.stringify({
          method: req.method,
          url: req.url,
        }));
        return;
      }

      res.writeHead(404, { 'Content-Type': 'application/json' });
      res.end(JSON.stringify({ error: 'Not found' }));
    });

    await new Promise<void>((resolve, reject) => {
      mockBackend.listen(0, '127.0.0.1', () => resolve());
      mockBackend.on('error', reject);
    });

    const backendAddr = mockBackend.address() as { port: number };
    backendPort = backendAddr.port;

    // Direct Next.js rewrites to our deterministic test mock backend
    process.env.BACKEND_URL = `http://127.0.0.1:${backendPort}`;

    // 2. Initialize Next.js app in dev mode (so rewrites evaluate BACKEND_URL dynamically)
    const projectDir = path.resolve(fileURLToPath(import.meta.url), '../../..');
    app = next({
      dev: true,
      dir: projectDir,
      hostname: '127.0.0.1',
      port: 0,
      customServer: true,
    });

    await app.prepare();
    const handle = app.getRequestHandler();

    nextServer = http.createServer((req, res) => {
      handle(req, res);
    });

    await new Promise<void>((resolve, reject) => {
      nextServer.listen(0, '127.0.0.1', () => resolve());
      nextServer.on('error', reject);
    });

    const nextAddr = nextServer.address() as { port: number };
    nextPort = nextAddr.port;
  }, 45000);

  afterAll(async () => {
    // Clean up all resources in proper order
    if (nextServer) {
      await new Promise<void>((resolve) => nextServer.close(() => resolve()));
    }
    if (app) {
      await app.close();
    }
    if (mockBackend) {
      await new Promise<void>((resolve) => mockBackend.close(() => resolve()));
    }

    if (originalBackendUrl !== undefined) {
      process.env.BACKEND_URL = originalBackendUrl;
    } else {
      delete process.env.BACKEND_URL;
    }
  });

  it('proves multiple independent Set-Cookie headers arrive without folding or corruption', async () => {
    const controller = new AbortController();
    const timeout = setTimeout(() => controller.abort(), 8000);

    const proxyUrl = `http://127.0.0.1:${nextPort}/api/v1/diagnostics/multi-cookie`;
    const response = await fetch(proxyUrl, {
      method: 'GET',
      headers: {
        'Accept': 'application/json',
      },
      signal: controller.signal,
    });
    clearTimeout(timeout);

    expect(response.status).toBe(200);

    // Modern Fetch API getSetCookie() returns array of raw Set-Cookie strings
    const setCookies = response.headers.getSetCookie ? response.headers.getSetCookie() : [];

    // Acceptance Criteria: array length of set-cookie header >= 2
    expect(setCookies.length).toBeGreaterThanOrEqual(2);
    expect(setCookies.length).toBe(3);

    // 1. Verify Auth Cookie (.AspNetCore.Identity.Application)
    const authCookie = setCookies.find((c) => c.startsWith('.AspNetCore.Identity.Application='));
    expect(authCookie).toBeDefined();
    expect(authCookie?.toLowerCase()).toContain('httponly');
    expect(authCookie?.toLowerCase()).toContain('samesite=lax');
    expect(authCookie?.toLowerCase()).toContain('path=/');

    // 2. Verify CSRF Token Cookie (XSRF-TOKEN - JavaScript readable)
    const xsrfCookie = setCookies.find((c) => c.startsWith('XSRF-TOKEN='));
    expect(xsrfCookie).toBeDefined();
    expect(xsrfCookie?.toLowerCase()).toContain('samesite=lax');
    expect(xsrfCookie?.toLowerCase()).not.toContain('httponly');

    // 3. Verify Antiforgery Cookie (.AspNetCore.Antiforgery.Token - HttpOnly, Secure, Expired date)
    const antiforgeryCookie = setCookies.find((c) => c.startsWith('.AspNetCore.Antiforgery.Token='));
    expect(antiforgeryCookie).toBeDefined();
    expect(antiforgeryCookie?.toLowerCase()).toContain('httponly');
    expect(antiforgeryCookie?.toLowerCase()).toContain('secure');
    expect(antiforgeryCookie?.toLowerCase()).toContain('samesite=lax');
    // Verify comma in expiration timestamp was NOT used to split/fold headers into corrupt pieces
    expect(antiforgeryCookie).toContain('expires=Wed, 21 Oct 2027 00:00:00 GMT');
  }, 15000);

  it('preserves request paths, query strings, and HTTP methods across rewrites', async () => {
    const controller = new AbortController();
    const timeout = setTimeout(() => controller.abort(), 8000);

    const proxyUrl = `http://127.0.0.1:${nextPort}/api/v1/echo-method?filter=active&pageSize=25`;
    const response = await fetch(proxyUrl, {
      method: 'POST',
      headers: {
        'Content-Type': 'application/json',
      },
      signal: controller.signal,
    });
    clearTimeout(timeout);

    expect(response.status).toBe(200);
    const body = await response.json();
    expect(body.method).toBe('POST');
    expect(body.url).toBe('/api/v1/echo-method?filter=active&pageSize=25');
  }, 15000);

  it('forwards client Cookie headers upstream to the backend', async () => {
    const controller = new AbortController();
    const timeout = setTimeout(() => controller.abort(), 8000);

    const proxyUrl = `http://127.0.0.1:${nextPort}/api/v1/diagnostics/multi-cookie`;
    const response = await fetch(proxyUrl, {
      method: 'GET',
      headers: {
        'Cookie': 'test_session_id=abc123xyz; user_pref=dark',
      },
      signal: controller.signal,
    });
    clearTimeout(timeout);

    expect(response.status).toBe(200);
    const body = await response.json();
    expect(body.receivedCookieHeader).toContain('test_session_id=abc123xyz');
    expect(body.receivedCookieHeader).toContain('user_pref=dark');
  }, 15000);

  it('forwards availability versions, CSRF and precondition statuses', async () => {
    const url = `http://127.0.0.1:${nextPort}/api/v1/availability`;
    const tag = (await fetch(url)).headers.get('etag');
    expect(tag).toBe('"0x000000000000000A"');
    const put = (headers: Record<string, string>) => fetch(url, { method: 'PUT', headers });
    const saved = await put({ 'If-Match': tag!, 'X-XSRF-TOKEN': 'fixture' });
    expect(saved.status).toBe(200);
    expect(await saved.json()).toEqual({ version: tag, csrf: 'fixture' });
    expect((await put({ 'If-Match': '"0x000000000000000B"' })).status).toBe(412);
    expect((await put({})).status).toBe(428);
  });
});
