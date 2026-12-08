# Changelog

## 0.1.0

First release.

- `OboTravelClient`: one `async` method for each of the 14 public search tools of the MCP server, each taking a request record with `init` properties, plus `CallToolAsync`, `ListToolsAsync`, `InitializeAsync` and `PingAsync`.
- Result records with nullable properties. Unknown fields are ignored, missing ones stay null, a field whose JSON type changed stays null, and every result keeps the structured answer in `Raw`.
- Errors as an abstract `OboTravelException` with `ToolException` and `TransportException`, carrying `Code`, `IsRetryable` and `RetryAfter`. Nothing retries or waits.
- Optional personal key sent in `X-OBO-Key`: refused over plain http to a remote host and when it holds anything but printable ASCII characters, never shown by `ToString` or in exception text.
- Redirects are never followed, answers are capped at 8 MB, and the timeout bounds the whole call including the body.
- No dependency beyond the framework: `HttpClient` and `System.Text.Json`. Targets .NET 8 and .NET 9.
- `samples/Quickstart` (run by a test against the mock) and `samples/LiveSearch` (run by hand only).
- A test suite that runs against an in-repo mock server.
