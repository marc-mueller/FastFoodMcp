# Catalog provenance

Refreshed on 2026-11-29 from the sibling `../FastFood` checkout. These are bundled,
editable demo snapshots, not live service discovery or configuration queries.
The MCP server does not require that checkout at runtime.

- **system.json:** Public controller routes from `src/services/*/*/Controllers`,
  including inherited OrderState, OrderActor and OrderWorkflow routes. Operational
  health, Dapr actor plumbing, event subscriptions and troubleshooting endpoints
  are not exhaustively cataloged. Dependencies summarize service invocation,
  actor hosting and local Compose infrastructure. The reverse proxy is Traefik
  and routes to frontends; frontend backend calls use Dapr. Catalog names such
  as `order-service` are friendly identifiers, not literal Dapr app IDs
  (`orderservice`). `repo` fields are paths relative to this repository.
- **flags.json:** The six names come from
  `src/common/FastFood.FeatureManagement.Common/Constants/FeatureFlags.cs`.
  False defaults match the consuming services' `appsettings.json`. Empty
  `environments` intentionally avoid inventing deployed dev/staging/prod values.
  Each flag has one primary service; LoyaltyProgram is also used by frontend-pos.
  Live Azure App Configuration overrides and contextual targeting are not evaluated.
- **errors.json:** Illustrative troubleshooting codes and procedures, not an
  inventory of errors emitted by FastFood. Service references use catalog names.
  Redis DNS names and runbook commands are scenario examples, not deployment facts.
- **Owners, Slack channels and internal runbook URLs:** Fictional training data.

When refreshing the catalog, compare it with the source application and keep
examples and tests aligned. Do not infer a live feature rollout from these files.
