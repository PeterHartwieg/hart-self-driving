# HART. Self Driving (`DrivenRides`)

Big Ambitions Workshop mod that drives taxi, private-driver, and own-car rides through the city instead of fading to black. Assembly, namespace, and mod ID remain `DrivenRides`.

## Docs
- `docs/implementation-plan.md`: active decisions, game facts, and failed approaches (read before changes).
- `CHECKS.md`: in-game checklist for the current milestone.
- `tools/agent-tests/MAC.md`: manual local `agentmac` fallback rig (port `28330`, `agentmac` lock, disposable FT saves only; verify installed snapshot before claiming a test).

## Commands
- Core + adapter tests (includes `CommentBanTests` and `MarkdownBanTests`): `dotnet test tests/DrivenRides.Core.Tests.csproj`
- Full traffic sweep and timing benchmark: `DR_TRAFFIC_SEEDS=500 dotnet test tests -c Release` (avoid concurrent builds).
- Build: `tools/build-mod.sh` (on Windows, reuses one shared Unity SDK across checkouts; do not clone or edit it).
- Markdown ban standalone: `tools/check-md-ban.sh`

## Constraints
- Never commit game DLLs, decompiled game code, Harmony binaries, or save files.
- `Core/` stays pure `netstandard2.1` (no Unity or game types); keep game calls in thin `unity/DrivenRides/` adapters.
- Each Harmony patch logs one `Active` or `Not active` line at startup with its method name.
- Never write mod state into saves (rides are transient; version a schema first if that ever changes).
- Ride fallback: clock runs at 1/3 speed during rides, Skip charges vanilla remaining time, and any failure must fall back to vanilla arrival or cancel cleanly.
- Neutral shipped names (no YouTube series or personal saves). Mark `README.md` checks `checked` only after in-game runs.
- Enforced by tests: no code comments outside directives and `docs/comment-excuses.md` (`CommentBanTests`); no new `.md`/`.mdx` files unless PR is labeled `docs-approved` (`tools/check-md-ban.sh`).
