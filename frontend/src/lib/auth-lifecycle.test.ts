import { afterEach, expect, it, vi } from 'vitest';
import { apiClient } from './api-client';
import { loginCurrentSession, logoutCurrentSession } from './auth';

it('refreshes identity-bound tokens across consecutive sessions and rejects stale or missing tokens', async () => {
  let identity = 'anonymous';
  let postLoginToken = '';
  const calls: string[] = [];
  vi.stubGlobal('fetch', vi.fn(async (url: string, options: RequestInit) => {
    calls.push(url);
    if (url.endsWith('/csrf')) {
      document.cookie = `XSRF-TOKEN=${identity}; path=/`;
      return new Response('{}', { status: 200 });
    }
    const token = new Headers(options.headers).get('X-XSRF-TOKEN');
    if (token !== identity) return new Response(null, { status: 400 });
    if (url.endsWith('/login')) {
      identity = JSON.parse(options.body as string).email;
      postLoginToken = token ?? '';
    } else if (url.endsWith('/logout')) identity = 'anonymous';
    return new Response(null, { status: 200 });
  }));
  for (const role of ['admin', 'admin', 'owner', 'admin']) {
    await loginCurrentSession(role, 'test');
    expect(document.cookie).toContain(`XSRF-TOKEN=${role}`);
    document.cookie = `XSRF-TOKEN=${postLoginToken}; path=/`;
    await expect(apiClient('/api/v1/auth/logout', { method: 'POST' })).rejects.toMatchObject({ status: 400 });
    document.cookie = 'XSRF-TOKEN=; Max-Age=0; path=/';
    await expect(apiClient('/api/v1/auth/logout', { method: 'POST' })).rejects.toMatchObject({ status: 400 });
    await logoutCurrentSession();
    expect(identity).toBe('anonymous');
    expect(document.cookie).toContain('XSRF-TOKEN=anonymous');
  }
  expect(calls.filter(path => path.endsWith('/login'))).toHaveLength(4);
});

afterEach(() => { vi.unstubAllGlobals(); document.cookie = 'XSRF-TOKEN=; Max-Age=0; path=/'; });

it('preserves successful logout and removes the old token if anonymous bootstrap fails', async () => {
  document.cookie = 'XSRF-TOKEN=old; path=/';
  let bootstraps = 0;
  vi.stubGlobal('fetch', vi.fn(async (url: string) => {
    if (url.endsWith('/csrf')) {
      bootstraps++;
      if (bootstraps === 1) { document.cookie = 'XSRF-TOKEN=authenticated; path=/'; return new Response('{}', { status: 200 }); }
      return new Response(null, { status: 503 });
    }
    return new Response(null, { status: 200 });
  }));
  await expect(logoutCurrentSession()).resolves.toBeUndefined();
  expect(document.cookie).not.toContain('XSRF-TOKEN=');
});
