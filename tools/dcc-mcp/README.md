# DCC Local MCP Server (`dcc-mcp`)

Zero-dependency Node.js MCP (Model Context Protocol) server over `stdio` that connects Antigravity / Codex / MCP clients directly to your local **Developer Control Center** instance (`http://127.0.0.1:5191`).

## Security guarantees
- Talks **only** to loopback HTTP (`127.0.0.1` / `localhost`).
- Never opens SQLite directly; all reads and writes go through DCC's validated HTTP API (preserving SQLite locking, idempotency, secret rejection, and append-only audit history).

## Available tools
- `dcc_status` — Health check and workspace counts.
- `dcc_overview` — Portfolio summary across all projects.
- `dcc_get_project_context` — 360° project context (repos, latest Codex checkpoint, environments, components, latest matrix, active alerts).
- `dcc_upsert_project` — Create or edit a project's name and description.
- `dcc_assign_repository` — Assign an inventoried repository to a project.
- `dcc_save_checkpoint` — Auto-create/reuse an open Codex session and save an immutable checkpoint.
- `dcc_setup_deployments` — Create standard environments (`TEST · QA · UAT · PROD`) and import local repos as components.
- `dcc_record_deployment` — 1-step auditable deployment + evidence + optional manual verification.
- `dcc_list_alerts` — List active or historical alert episodes.
