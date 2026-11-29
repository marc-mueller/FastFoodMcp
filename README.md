# FastFood MCP

A .NET 11 demo of a custom Model Context Protocol server using the official
Microsoft-maintained [MCP C# SDK](https://github.com/modelcontextprotocol/csharp-sdk).
Both hosts expose the same ten read-only tools for error troubleshooting, service
dependencies and feature flags, backed by three local JSON files.

## Requirements and versions

- [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0), version
  **11.0.100** or a later patch in that feature band (see `global.json`).
- **ModelContextProtocol 2.4.0** and **ModelContextProtocol.AspNetCore 2.4.0**,
  the latest stable releases verified on 2026-11-29.
- Windows, macOS or Linux. Docker is optional.

FastFood itself is not required to run this sample. The catalog was refreshed
against the sibling `../FastFood` repository; see [data provenance](data/README.md)
for the distinction between source-derived metadata and illustrative data.

## Build and test

Run from the repository root:

```bash
dotnet restore
dotnet build --configuration Release --no-restore --warnaserror
dotnet test --configuration Release --no-build --no-restore
```

The tests cover JSON loading/reloading, fuzzy matching, all ten tools through an
SDK HTTP client, current and older protocol clients, tool errors, HTTP security,
and launching the real stdio host from an unrelated working directory.
CI runs these checks on pull requests and before publishing the stdio image.

## HTTP server

```bash
dotnet run --project src/FastFoodMcpHttp
```

Connect a **Streamable HTTP** MCP client to `http://localhost:5000/mcp`.
The host is stateless: it does not allocate sessions or send `Mcp-Session-Id`.
Standalone GET streams, DELETE session termination, and legacy `/mcp/sse`
endpoints are intentionally unavailable. Streamable HTTP POST responses may use
JSON or an SSE response stream; this is distinct from the obsolete SSE transport.

```bash
curl http://localhost:5000/health
```

For a manual protocol handshake with an older initialize-based client:

```bash
curl http://localhost:5000/mcp \
  -H 'Content-Type: application/json' \
  -H 'Accept: application/json, text/event-stream' \
  -d '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"curl-demo","version":"1.0"}}}'
```

The SDK handles current protocol discovery and older client negotiation. Prefer
an MCP client for normal use so it manages protocol headers and message framing.

### Optional API key authentication

Authentication is disabled by default for the loopback demo. Enable it with
environment variables or .NET user secrets, keeping the key out of source control:

```bash
export FastFoodMcp__Auth__ApiKey__Enabled=true
export FastFoodMcp__Auth__ApiKey__Key='your-demo-key'
dotnet run --project src/FastFoodMcpHttp
```

Clients then send `X-API-Key: your-demo-key` on **every** MCP request. Customize the
header using `FastFoodMcp__Auth__ApiKey__HeaderName`. Startup fails if authentication
is enabled without a key. `/health` stays public; browser preflight requires no key.

HTTP binds to loopback by default and accepts only loopback Host names. Requests
with an Origin header must match `FastFoodMcp:AllowedOrigins`; the defaults allow
the MCP Inspector at `http://localhost:6274` and `http://127.0.0.1:6274`. Native
clients without an Origin header are supported. CORS permits POST from these origins.

For a remote deployment, configure the exact `AllowedHosts`, allowed browser
origins and listening URL. Supply HTTPS through Kestrel or a TLS reverse proxy.
The API key is a demo authentication scheme, not a full MCP OAuth implementation.
Use OAuth bearer-token validation, protected-resource metadata and authorization
for an interoperable authenticated remote server; interactive OIDC login alone
is not API authentication.

## Local stdio server

Publish once, then have the MCP client execute the published DLL:

```bash
dotnet publish src/FastFoodMcpStdio --configuration Release --output artifacts/stdio
dotnet artifacts/stdio/FastFoodMcpStdio.dll
```

The process waits for MCP messages on stdin. Stdout is reserved for JSON-RPC;
all logs go to stderr. Keep the entire publish directory, including `data/`.
Data paths resolve relative to the application, independent of the client's
working directory. Publishing first avoids build output on the protocol stream.

### Docker stdio server

With Docker running:

```bash
dotnet publish src/FastFoodMcpStdio --configuration Release /t:PublishContainer
docker run -i --rm fastfoodmcp
```

Keep stdin open with `-i`; do not allocate a TTY (`-t`). The SDK builds the .NET 11
Alpine runtime image and includes the catalog. The publish workflow updates the
image when the host, shared library, data, tests or SDK configuration changes.

## Interactive demos with MCP Inspector

[MCP Inspector](https://github.com/modelcontextprotocol/inspector) is actively
maintained and is a useful demo client: discover tools, inspect their schemas,
fill in arguments and view results and protocol messages without an AI assistant.
The examples below pin **2.17.0** (released 2026-11-27) for repeatable workshops.
Use `@latest` instead of `@2.17.0` to pick up newer releases.

Install Node.js and npm first. Inspector 2.17.0 supports Node **22.23.4+ on 22.x**,
**24.22.1+ on 24.x**, or **26.12.1+**; check with `node --version`.
Run these commands from this repository's root. No global Inspector installation
is needed; `npx` downloads the selected version on first use.

### Inspect the running HTTP server

Start FastFood MCP in terminal 1:

```bash
dotnet run --project src/FastFoodMcpHttp
```

In terminal 2, launch the Inspector with the endpoint preconfigured:

```bash
npx -y @modelcontextprotocol/inspector@2.17.0 --transport http --server-url http://localhost:5000/mcp
```

Open the browser address printed by the Inspector (normally
`http://localhost:6274`), select the supplied server and connect. The transport
is **Streamable HTTP**, and the endpoint is **`/mcp`**. If API key authentication
is enabled, add the custom header `X-API-Key` with your configured key in the
server's connection settings before connecting. The Inspector's own UI/API
authentication is separate from the FastFood server's API key.

Inspector v2 uses a web server on port 6274; old instructions for the v1 MCP
proxy on port 6277 no longer apply. Keep the HTTP server running while exploring;
stopping the Inspector does not stop that independently launched server.

### Inspect the stdio server

For a workshop, publish first and let the Inspector launch the resulting process:

```bash
dotnet publish src/FastFoodMcpStdio --configuration Release --output artifacts/stdio
npx -y @modelcontextprotocol/inspector@2.17.0 -- dotnet artifacts/stdio/FastFoodMcpStdio.dll
```

Open the printed browser URL, select the supplied stdio server and connect.
Unlike HTTP, stdio attaches to the process the Inspector starts; do not start a
separate stdio server in another terminal. Disconnect when finished, then stop
the Inspector with Ctrl+C before launching another demo on the same port.

The earlier `dotnet run --project ...` style also works. Build separately, then
skip building/restoring during the MCP connection to keep stdout clean:

```bash
dotnet build src/FastFoodMcpStdio --configuration Release
npx -y @modelcontextprotocol/inspector@2.17.0 -- dotnet run --no-build --no-restore --no-launch-profile --configuration Release --project src/FastFoodMcpStdio/FastFoodMcpStdio.csproj
```

### A short walkthrough for either transport

1. Connect, open **Tools** and list the tools. There should be **10**.
2. Select `get_service`, inspect its input/output schemas, set `name` to
   `order-service` and run it. Show the returned endpoints and dependencies.
3. Run `find_endpoint` with `name=order-service` and `path=OrderWorkflow`.
4. Run `flag_status` with `key=UseWorkflowImplementation` and `environment=dev`.
   Explain that this reads the bundled catalog, not live application configuration.
5. Run `explain_error` with `code=E214` to demonstrate an `isError` result and
   the suggestion for `E2145`; retry with the correct code.
6. Inspect the protocol messages and structured results. This sample exposes
   tools only, so it does not advertise resources or prompts.

### Optional Inspector CLI checks

The same package can demonstrate discovery and invocation without a browser:

```bash
# HTTP: keep the HTTP server running in another terminal.
npx -y @modelcontextprotocol/inspector@2.17.0 --cli --transport http --server-url http://localhost:5000/mcp --method tools/list
npx -y @modelcontextprotocol/inspector@2.17.0 --cli --transport http --server-url http://localhost:5000/mcp --method tools/call --tool-name get_service --tool-arg name=order-service

# Stdio: the Inspector launches and closes the published process for each call.
npx -y @modelcontextprotocol/inspector@2.17.0 --cli dotnet artifacts/stdio/FastFoodMcpStdio.dll --method tools/list
npx -y @modelcontextprotocol/inspector@2.17.0 --cli dotnet artifacts/stdio/FastFoodMcpStdio.dll --method tools/call --tool-name get_service --tool-arg name=order-service
```

For authenticated HTTP CLI calls, add `--header "X-API-Key: your-demo-key"`.
Use `--format json` for machine-readable output. A tool error exits with code 5
in Inspector v2, which is useful when demonstrating failed calls in scripts.

See the [Inspector releases](https://github.com/modelcontextprotocol/inspector/releases)
and [v1-to-v2 migration guide](https://github.com/modelcontextprotocol/inspector/blob/2.17.0/docs/v1-to-v2-migration.md)
for maintenance status and changes from older demos.

## VS Code / GitHub Copilot

Add `.vscode/mcp.json` (VS Code uses the `servers` key):

```json
{
  "servers": {
    "fastfood-http": {
      "type": "http",
      "url": "http://localhost:5000/mcp"
    },
    "fastfood-stdio": {
      "type": "stdio",
      "command": "dotnet",
      "args": ["${workspaceFolder}/artifacts/stdio/FastFoodMcpStdio.dll"]
    }
  }
}
```

Enable whichever transport you want to demonstrate. If this configuration lives
in the FastFood application workspace, replace the DLL path with the absolute
path to the published MCP server.

For HTTP authentication, use a password input:

```json
{
  "servers": {
    "fastfood-http": {
      "type": "http",
      "url": "http://localhost:5000/mcp",
      "headers": { "X-API-Key": "${input:fastfood-api-key}" }
    }
  },
  "inputs": [
    {
      "id": "fastfood-api-key",
      "type": "promptString",
      "description": "FastFood MCP API key",
      "password": true
    }
  ]
}
```

For Docker, use `"command": "docker"` and
`"args": ["run", "-i", "--rm", "fastfoodmcp"]` in a stdio entry.
Other clients may use a different configuration schema.

## Tools

All tools have explicit stable names, descriptions, input/output schemas, and
read-only, non-destructive, idempotent, closed-world annotations. They read the
local catalog; they do not call or modify FastFood services.

| Tool | Arguments | Result |
| --- | --- | --- |
| `explain_error` | `code` | Explanation, causes, fix steps and references |
| `search_errors` | `query`, optional `limit` (1–50, default 10) | Matching errors sorted by code before limiting |
| `suggest_fix` | `code` | Ordered array of fix-step strings |
| `get_service` | `name` | Description, source path, owners, dependencies and endpoints |
| `list_dependencies` | `name`, optional `direction` (`inbound` or `outbound`) | Direct dependencies; no recursive depth parameter |
| `find_endpoint` | `name`, optional `path` substring | Matching endpoints sorted by path and method |
| `service_owner` | `name` | First owning team and its catalog contacts |
| `list_flags` | Optional `service` | Flags filtered by their primary service |
| `get_flag` | `key` | Definition, default and catalog environment overrides |
| `flag_status` | `key`, `environment` | Catalog environment value, or default if absent |

Lookups are case-insensitive. Missing records and invalid arguments produce MCP
`isError: true` results, with close-name suggestions where available. A successful
search/filter with no matches returns an empty array. Unexpected implementation
exceptions are logged and sanitized by the SDK rather than exposing internal
details. Expected lookup and validation failures are handled by a shared tool
filter and logged at Information level, without an unhandled-exception stack trace.

### Structured results

Successful results include both `structuredContent` and text content for clients
that need it. In the current protocol, arrays are returned directly in
`structuredContent`. For older protocols, the SDK adapts non-object results to a
`{"result": [...]}` wrapper and adjusts the advertised output schema. Clients
should follow that schema rather than assuming a fixed wrapper.

Flag values retain an explicit typed representation. For example, calling
`flag_status` with `{"key":"UseWorkflowImplementation","environment":"dev"}` returns:

```json
{
  "key": "UseWorkflowImplementation",
  "environment": "dev",
  "value": {
    "kind": "boolean",
    "booleanValue": false,
    "json": "false"
  }
}
```

This is a catalog fallback, not a live evaluation of Azure App Configuration,
percentage rollout, user targeting or time-based filters.

### Schema portability and null values

Both hosts apply the same schema policy when registering tools. Nullable fields
use `anyOf` with an explicit `null` branch instead of a multi-type `type` array.
This preserves which values are accepted while avoiding Inspector's type-union
portability warnings. Optional parameters stay optional and still accept explicit
nulls; they are not replaced with empty strings or made required.

`get_flag.default` and `flag_status.value` are required, non-null `FlagValue`
objects. A null flag value is represented by `{"kind":"null","json":"null"}`.
An explicit null environment override wins over the flag's default. Variants
and environment values retain their original JSON representation, with a shared
schema explicitly describing null, boolean, number, string, array and object
values, including nested values. A null variant collection remains distinct from
an empty array.

Serialization is unchanged: the SDK omits null object properties such as an
unused `stringValue`; null array elements and JSON null environment values remain
null. Inspector 2.17.0 strict checks report **0 errors and 0 warnings** for all ten
tools over both transports. This is a portability check, not a guarantee that
every provider's restricted schema dialect supports the same constructs.

## Demo prompts

- “Explain error E2145 and suggest the first troubleshooting steps.”
- “Search the error catalog for Redis and show the remediation checklist.”
- “What does order-service do, and which services depend on it?”
- “Find the OrderWorkflow endpoints and the owners of order-service.”
- “Which service handles kitchen item completion? Show its exact route.”
- “List order-service feature flags and explain UseWorkflowImplementation.”
- “Show the catalog default for DynamicPricing and explain whether this tells us its live value.”

Suggested assistant instructions:

```text
Use the FastFood MCP tools for catalog questions about services, errors and flags.
Check exact endpoint paths with find_endpoint before writing integration code.
Check both dependency directions before describing a change's impact.
On a lookup error, use the returned suggestions or search_errors.
Treat owner contacts, runbooks and error codes as demo data.
Do not present catalog flag values as live production configuration.
```

## Layout and extending the sample

- `src/FastFoodMcp`: shared tools, models, JSON stores and fuzzy matching.
- `src/FastFoodMcpHttp`: ASP.NET Core Streamable HTTP host and demo API key gate.
- `src/FastFoodMcpStdio`: Generic Host with stdio transport and stderr logging.
- `data`: shared catalog copied into both build and publish outputs.
- `tests/FastFoodMcp.UnitTests`: infrastructure and tool regression tests.
- `tests/FastFoodMcpHttp.IntegrationTests`: HTTP protocol, security and stdio tests.

Add a class marked `[McpServerToolType]` and methods marked `[McpServerTool]` in
the shared library; both hosts discover it through `WithFastFoodTools`.
This shared registration uses the SDK's `McpServerTool.Create` factory with
`SchemaCreateOptions` to customize schemas while retaining attribute metadata
and dependency injection for each invocation.
Use a deliberate tool name, useful descriptions, typed results and accurate
annotations. Use `ToolErrors.RequireText`, `ToolErrors.NotFound` or
`ExpectedToolException` for safe, actionable lookup and validation failures.
The shared `WithFastFoodTools` filter converts only these expected failures into
`isError: true` results. Other exceptions, protocol errors and cancellation retain
the SDK's normal handling.

The JSON stores reload files after edits and retain the last valid data if a
reload fails. Edit the deployed `data/` files to demonstrate reloads; editing
repository sources requires copying or rebuilding to update the output copy.
Replace these stores with injected backend clients when moving beyond the demo.

## Migration notes

This update moves from .NET 10 / MCP SDK 1.1.0 to .NET 11 / SDK 2.4.0.
HTTP clients must use `/mcp` with Streamable HTTP. Legacy SSE endpoints and
HTTP session behavior are no longer part of this sample. Tool names are preserved,
but failed lookups now report tool errors. The catalog replaces fictional
`checkout.newAddressForm` and `pricing.experimentA` flags with current FastFood
flag names and updates routes to the actual controller APIs.

References: [SDK 2.4.0 release](https://github.com/modelcontextprotocol/csharp-sdk/releases/tag/v2.4.0),
[transport guidance](https://github.com/modelcontextprotocol/csharp-sdk/blob/v2.4.0/docs/concepts/transports/transports.md),
[stateless servers](https://github.com/modelcontextprotocol/csharp-sdk/blob/v2.4.0/docs/concepts/stateless/stateless.md),
[tools and structured output](https://github.com/modelcontextprotocol/csharp-sdk/blob/v2.4.0/docs/concepts/tools/tools.md).
