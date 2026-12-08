# WeekendsApi sample

An ASP.NET Core minimal API with one endpoint, `GET /weekends/{city}`, that answers with the lowest priced upcoming weekends of a city. It uses `AddOboTravel()` and only the two catalogue tools `search_destinations` and `find_cheapest_weekends`: no live price search.

Run it by hand only:

```bash
cd samples/WeekendsApi
dotnet run
curl http://localhost:5000/weekends/Lisbon
```

`dotnet run` prints the address it listens on; use that one if it differs.

```json
[
  { "check_in": "2027-05-14", "check_out": "2027-05-16", "total": "180 USD", "search_url": "https://..." }
]
```

(The values above come from the mock server of the tests; real answers differ.)

- Every request for a city that is not in the cache makes two catalogue calls to our server, and they count against the limits of your IP address or key. If you make the endpoint public, put it behind your own rate limit.
- Each city's answer is kept in memory (`IMemoryCache`) for 12 hours, at most 1000 cities. An error is not cached.
- The totals are indicative, from tracked prices: confirm them with a live search. `search_url` is passed on exactly as received.
- Nothing runs at start-up: no warm-up, no background work, no timer. The client is built on the first request.
- A city shorter than 2 or longer than 80 characters gets 400 with `{"code":"INVALID_CITY"}`, without a call.
- An error of the client gets 502 with `{"code": ..., "retryable": ...}`; when it is retryable and the server sent a hint, 429 with a `Retry-After` header instead. The server's message is never passed on.

## Configuration

Set these in `appsettings.json`, as environment variables (`OboTravel__ApiKey`) or on the command line. Neither is logged.

| Key | Meaning |
| --- | --- |
| `OboTravel:BaseUrl` | Another MCP endpoint. Optional. |
| `OboTravel:ApiKey` | Your personal key, sent as `X-OBO-Key`. Optional. Keep it out of files you commit. |

A key with a plain http base URL to a host other than localhost, 127.0.0.1 or ::1 is refused when the client is built, so the first request then fails.
