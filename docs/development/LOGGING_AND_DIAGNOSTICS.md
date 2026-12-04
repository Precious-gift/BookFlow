# BookFlow Logging and Diagnostics Guide

## 1. Overview and Architecture

BookFlow uses **Serilog** as its primary logging infrastructure, integrated into ASP.NET Core with structured log event enrichment, asynchronous file streaming, and multi-layered sensitive data redaction.

The logging system is designed to provide complete operational visibility for local debugging and production troubleshooting without leaking sensitive information (passwords, tokens, authorization cookies, connection strings).

```
   HTTP Request / Application Event
                 │
                 ▼
       RedactingLogger (ILogger<T>)
      (Sanitizes structured keys)
                 │
                 ▼
          Serilog Pipeline
  ┌──────────────┼──────────────┐
  │              │              │
  ▼              ▼              ▼
Enrichers    Text Formatter  Request Logging
(TraceId,   (Regex Redactor) (Method, Path,
 Machine,                     Status, Elapsed)
 Thread)         │
                 ▼
        ┌─────────────────┬─────────────────┐
        ▼                 ▼                 ▼
   Console Sink     General File Sink   Error File Sink
 (Colorized/Plain)  (Daily Rolling)   (Daily Rolling, >=Error)
```

---

## 2. Where Log Files Are Stored

By default, backend log files are written to the dedicated directory:

```text
BookFlow/
  backend/
    logs/
      bookflow-20261105.log
      bookflow-errors-20261105.log
```

### Configurable Directory Path

The log directory is fully configurable via configuration or environment variables:

- **`appsettings.json`**:
  ```json
  "Serilog": {
    "LogDirectory": "logs"
  }
  ```
- **Environment Variable**:
  ```bash
  Serilog__LogDirectory=/var/log/bookflow
  ```

Paths can be either:
- **Relative** (e.g. `"logs"`): Resolved automatically to `backend/logs` when running from the development workspace, or relative to the application content root in deployed environments.
- **Absolute** (e.g. `C:\Logs\BookFlow` or `/var/log/bookflow`): Used directly.

All log files and the `backend/logs/` directory are excluded from Git version control via `.gitignore`.

---

## 3. Daily Rolling and Retention Policy

Log files roll automatically at midnight and are bounded by size and retention limits:

| Parameter | Configuration Key | Default Value | Description |
|---|---|---|---|
| **Interval** | Code (`RollingInterval.Day`) | Daily | Files roll over every 24 hours at 00:00 UTC/local time. |
| **Retention** | `Serilog:RetainedFileCountLimit` | `30` | Only the most recent 30 files are retained; older files are deleted automatically. |
| **File Size Limit**| `Serilog:FileSizeLimitBytes` | `31457280` (30 MB) | Max file size before a numbered segment (`_001.log`) is created. |
| **Process Sharing**| Code (`shared: true`) | `true` | Allows concurrent process/test execution without locking log files. |

### File Name Conventions

- **General Logs (All Events >= Information)**:
  `bookflow-YYYYMMDD.log` (e.g., `bookflow-20261105.log`)
- **Error Logs (Events >= Error only)**:
  `bookflow-errors-YYYYMMDD.log` (e.g., `bookflow-errors-20261105.log`)

---

## 4. How to Find Errors Fast

When investigating an application error or outage:

1. **Open the dedicated Error Log**:
   ```powershell
   Get-Content backend/logs/bookflow-errors-20261105.log -Tail 50
   ```
   This file contains **only** `[ERR]` (Error) and `[FTL]` (Fatal) entries, filtering out routine HTTP and information events.

2. **Locate the TraceId**:
   Every log entry includes a `[TraceId: <id>]` tag, for example:
   ```text
   [2026-11-05 08:35:43.127 +01:00] [ERR] [Serilog.AspNetCore.RequestLoggingMiddleware] [TraceId: 7a3965862272490bc9619d9373c9456d] [Env: Development] HTTP POST /api/v1/auth/change-password responded 500 in 218.6917 ms
   ```

3. **Search for All Events in that Request**:
   Use the `TraceId` to grep the general log for the full request lifecycle:
   ```powershell
   Select-String -Path "backend/logs/bookflow-20261105.log" -Pattern "7a3965862272490bc9619d9373c9456d"
   ```

---

## 5. Tracing an HTTP Request Using TraceId

Every HTTP request passing through BookFlow is tagged with an ASP.NET Core `TraceIdentifier` or active W3C `Activity.Current.Id`.

### Tracing Flow

```
1. Client Request
       │
2. ExceptionHandlingMiddleware & ForwardedHeaders
       │  (Extracts client IP, initializes TraceId)
3. Serilog Request Logging
       │  (Enriches DiagnosticContext with TraceId, ClientIp, Query, Endpoint)
4. Application Processing / Controller / Services
       │  (Logs diagnostic events with TraceId)
5. ProblemDetails Response
          (Includes traceId extension field in JSON for client correlation)
```

### ProblemDetails to Log Correlation

When an API client receives an HTTP 500, 400, 404, or 409 response, the RFC 7807 JSON contains a `traceId`:

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.6.1",
  "title": "An unexpected error occurred.",
  "status": 500,
  "detail": "An unexpected error occurred while processing your request.",
  "instance": "/api/v1/diagnostics/internal-error",
  "traceId": "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01"
}
```

Simply search `backend/logs/` for `00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01` to view the exact exception and stack trace on the server.

---

## 6. Inspecting Exceptions and Stack Traces

Unhandled exceptions are intercepted by `ExceptionHandlingMiddleware`, which:
1. Attaches the exception to Serilog's `IDiagnosticContext`.
2. Emits a structured `_logger.LogError(...)` entry with complete exception type, message, and stack trace.
3. Automatically redacts connection string passwords and credentials in the message and stack trace.
4. Serializes a secure, generic RFC 7807 `ProblemDetails` response to the client (stack traces are never exposed to API callers).

---

## 7. Changing Log Levels

Log levels are controlled via configuration without code changes:

### `appsettings.json` (Production Base)

```json
{
  "Serilog": {
    "LogDirectory": "logs",
    "RetainedFileCountLimit": 30,
    "FileSizeLimitBytes": 31457280,
    "MinimumLevel": {
      "Default": "Information",
      "Override": {
        "Microsoft": "Warning",
        "Microsoft.AspNetCore": "Warning",
        "Microsoft.EntityFrameworkCore": "Warning",
        "Microsoft.EntityFrameworkCore.Database.Command": "Warning",
        "System": "Warning"
      }
    }
  }
}
```

### `appsettings.Development.json` (Local Development)

```json
{
  "Serilog": {
    "MinimumLevel": {
      "Default": "Information",
      "Override": {
        "Microsoft": "Information",
        "Microsoft.AspNetCore": "Warning",
        "Microsoft.EntityFrameworkCore": "Warning",
        "Microsoft.EntityFrameworkCore.Database.Command": "Warning"
      }
    }
  }
}
```

> [!TIP]
> `Microsoft.EntityFrameworkCore.Database.Command` is set to `Warning` by default to prevent leaking SQL query parameters and flooding log files. To debug SQL statements temporarily, set it to `Information`.

### Changing at Runtime via Environment Variables

```bash
# Set general minimum level to Debug
export Serilog__MinimumLevel__Default="Debug"

# Enable detailed EF Core SQL statement logging temporarily
export Serilog__MinimumLevel__Override__Microsoft__EntityFrameworkCore__Database__Command="Information"
```

---

## 8. Diagnosing Authentication and Database Issues Safely

BookFlow implements three-tiered security redaction:

1. **`RedactingLogger`**: Strips sensitive structured property values (`password`, `token`, `secret`, `key`, `pwd`) at the `ILogger<T>` entry point.
2. **`SensitiveDataEnricher`**: Scans Serilog `LogEvent.Properties` and replaces sensitive keys with `[REDACTED]`.
3. **`RedactingTextFormatter`**: Applies regex pattern replacement on the final rendered string before writing to disk or console.

### Safe Authentication Diagnostics

The following diagnostic events are logged:
- **Failed Login (Non-existent user)**: `Authentication failed: User with email user@example.com not found.` (Level: `Warning`)
- **Failed Login (Bad password)**: `Authentication failed for user 42 (Email: user@example.com). Reason: IsLockedOut=False, IsNotAllowed=False, RequiresTwoFactor=False` (Level: `Warning`)
- **Successful Login**: `User 42 successfully signed in.` (Level: `Information`)
- **Failed Registration**: `Registration failed: Account with email user@example.com already exists.` (Level: `Warning`)
- **Admin Startup Provisioning**: `Initial administrator successfully provisioned for email admin@bookflow.local.` or `Administrator account already exists. Skipping startup provisioning.`

**Never Logged**:
- Passwords (`request.Password`, `newPassword`, `currentPassword`).
- Identity password hashes.
- Security stamp values.
- Antiforgery / CSRF tokens (`X-XSRF-TOKEN`, `.AspNetCore.Antiforgery`).
- Auth session cookies (`.AspNetCore.Identity.Application`).

### Safe Database Diagnostics

When a database connection error occurs:
- Database host, catalog name, and SQL error codes are preserved for diagnostics.
- Passwords in connection strings (`Password=...;`, `pwd=...;`) are automatically replaced with `Password=[REDACTED];`.

---

## 9. Sample Log Entries

### Normal HTTP Request (Success)

```text
[2026-11-05 08:36:41.623 +01:00] [INF] [Serilog.AspNetCore.RequestLoggingMiddleware] [TraceId: 3a714cb32417c5dedce8a7caf72a9ad1] [Env: Development] HTTP GET /swagger/v1/swagger.json responded 200 in 148.6707 ms
```

### Authentication Failure (Safe Warning)

```text
[2026-11-05 08:35:43.705 +01:00] [WRN] [BookFlow.Infrastructure.Services.AuthService] [TraceId: 8d21c87dc46850d3fb5de2e57124aadb] [Env: Development] Authentication failed for user 38c7efc0-54b9-4c28-9721-a3f2956cf2eb (Email: owner@bookflow.local). Reason: IsLockedOut=False, IsNotAllowed=False, RequiresTwoFactor=False
```

### Database Connection Failure with Redacted Credentials

```text
[2026-11-05 08:35:43.127 +01:00] [ERR] [BookFlow.Api.Middleware.ExceptionHandlingMiddleware] [TraceId: 7a3965862272490bc9619d9373c9456d] [Env: Development] Unhandled exception occurred while processing HTTP GET /api/v1/diagnostics/internal-error. TraceId: 7a3965862272490bc9619d9373c9456d
System.InvalidOperationException: Fatal SQL Server connection timeout: Server=db.production;Database=BookFlowDb;User Id=sa;Password=[REDACTED]; at Microsoft.Data.SqlClient.SqlConnection.Open()
   at BookFlow.Api.TestEndpoints.DiagnosticsEndpoints.<>c.<MapDiagnosticEndpoints>b__0_0() in C:\Users\Falaye Precious-gift\Documents\SAAS_APPS\BookFlow\backend\src\BookFlow.Api\TestEndpoints\DiagnosticsEndpoints.cs:line 14
   at Microsoft.AspNetCore.Http.RequestDelegateFactory.<>c__DisplayClass101_0.<Create>b__0(HttpContext httpContext)
   at BookFlow.Api.Middleware.ExceptionHandlingMiddleware.InvokeAsync(HttpContext context) in C:\Users\Falaye Precious-gift\Documents\SAAS_APPS\BookFlow\backend\src\BookFlow.Api\Middleware\ExceptionHandlingMiddleware.cs:line 32
```

---

## 10. Production Deployment Guidelines

When running in containerized or Linux/Kubernetes environments:

1. **Mount a Persistent Volume**:
   Mount `/app/logs` or configure `Serilog__LogDirectory=/var/log/bookflow`.
2. **Ensure File Permissions**:
   The application user running Kestrel requires write permissions on the target log directory.
3. **Keep `retainedFileCountLimit` Configured**:
   Prevents disk exhaustion on long-running nodes.
4. **Console Log Shipping**:
   Console logging remains enabled and writes structured logs with timestamps and levels, compatible with Docker, Kubernetes, AWS CloudWatch, and GCP Cloud Logging drivers.

