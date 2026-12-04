# AGENTS.md

Guidance for coding agents that work in this repository.

## Docs

Read the doc for an area before you change code in that area.

| Doc | Content |
|-----|---------|
| [docs/backend.md](docs/backend.md) | Domain structure, new features, DI, API versioning, error responses, database, object storage, tests |
| [docs/backend/](docs/backend/) | Rules for entities, features, DTOs and mappers, endpoints (HTTP, gRPC, MCP), concurrency (a version, a run again, or a lock), domain events, EF configurations, feature telemetry, and the audit log |
| [docs/backend/source-generators.md](docs/backend/source-generators.md) | When to use a source generator and when reflection is allowed |
| [docs/backend/code-style.md](docs/backend/code-style.md) | The C# style rules that the build enforces in each project and script, such as raw string literals (FSTSTR001) |
| [docs/backend/attachments.md](docs/backend/attachments.md) | Files on an entity: the upload rules, the type check, the presigned URLs, the order of the writes, and the steps to add attachments in the Server and the SPA |
| [docs/backend/background-jobs.md](docs/backend/background-jobs.md) | Work after the commit of a save: a job and its handler, `QueueJob`, idempotency, retries, queues and noisy neighbors, the `Server:Role` setting and a split deploy, and the jobs dashboard |
| [docs/telemetry.md](docs/telemetry.md) | Traces, metrics, logs, `Trace`, `AddEvent`, `Here()`, `TraceRoot`, `TraceContext`, named queries |
| [docs/messages.md](docs/messages.md) | The text of error messages, alerts, toasts, and labels |
| [docs/multi-tenancy.md](docs/multi-tenancy.md) | Tenant isolation |
| [docs/authentication.md](docs/authentication.md) | BFF login flow, auth providers, test users |
| [docs/frontend.md](docs/frontend.md) | Frontend structure, API client, query hooks, routes, forms |
| [docs/frontend/](docs/frontend/) | Rules for server state, client state, code style, and tests |
| [docs/examples.md](docs/examples.md) | The example code, its markers, and the script that deletes it |
| [docs/specs/](docs/specs/) | The specs of a domain or an effort. Start a new spec from [TEMPLATE.md](docs/specs/TEMPLATE.md): each rule has an ID, and a test names the ID |
| [docs/csharp-repl.md](docs/csharp-repl.md) | CSharpRepl in the running server: the hook wiring and the Development-only guards |
| [docs/template-updates.md](docs/template-updates.md) | Merge new template commits into the app with `scripts/template-merge.cs` of the template |

The pattern rules are in `docs/backend/` and `docs/frontend/`. Before you write code in an area, read its rule doc. Obey the rules in it.

To add a Server feature, use the `backend-feature` skill. To add the SPA pages of a feature (a list, a detail page, a create or edit form, or a search picker), use the `frontend-feature` skill.

## Run the application

The `aspire-cli` skill gives the commands to start, wait for, inspect, restart, and stop the stack.

1. Before you make changes, start the stack and make sure that all resources are healthy.
2. If you change `AppHost.cs`, restart the stack. Other code changes hot-reload.
3. If a resource fails, read its logs and traces before you change code. The `aspire-telemetry` skill gives the commands.
4. To run C# in the live server (inspect DI or data, send a MediatR request, patch a method), use the `csharprepl` skill.

## Build and test

```bash
dotnet tool restore
dotnet build FullstackTemplate.slnx
dotnet test --solution FullstackTemplate.slnx

cd frontend
pnpm install
pnpm build
pnpm lint
pnpm test
pnpm test:e2e
```

## Rules

- Put each entrypoint (HTTP, gRPC, MCP) in the folder of its feature, not in a separate project. Each entrypoint is optional. Add only the entrypoints that the callers of the feature need. See [docs/backend/endpoints.md](docs/backend/endpoints.md).
- Use pnpm for the frontend. Do not use npm.
- Warnings fail the build: `TreatWarningsAsErrors` in `Directory.Build.props` and `--max-warnings=0` in `pnpm lint`. Correct the cause of a warning. To accept a .NET warning, add its code to `NoWarn` with a comment that gives the reason. ESLint ignores an `eslint-disable` or other config comment (`noInlineConfig`). To turn a rule off for a file, add a block for that file to `frontend/eslint.config.js` with a comment that gives the reason. The C# style rules are in `.editorconfig`, and `EnforceCodeStyleInBuild` runs them in the build, so a style break also fails it.
- Use `docker compose` with a space. Do not use `docker-compose`.
- Do not install the Aspire workload. It is obsolete.
- Do not use persistent containers early in development. They keep state between restarts.
- If you change the Server API, use the `api-contract` skill.

## Aspire

- Before you add a resource, use the `list integrations` tool. Use the integration version that matches `Aspire.AppHost.Sdk`.
- Get the docs for an integration with the `get integration docs` tool, then obey them.
- To update Aspire, run `aspire update`. Then update the other packages for compatibility.
- Prefer the official docs: https://aspire.dev, https://learn.microsoft.com/dotnet/aspire, and https://nuget.org.

## MCP tools

- **Aspire MCP**: resources, console logs, structured logs, traces, and integrations.
- **Playwright MCP**: browser tests. Get the endpoint URLs from the `list resources` tool.
