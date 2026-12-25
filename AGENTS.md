# HART. Self Driving mod for Big Ambitions

A Workshop mod that makes taxi, private-driver and own-car rides drive through the city instead of fading to black. Read `docs/implementation-plan.md` first: it lists the decisions in force, the game facts behind them and the approaches that failed. `CLAUDE.local.md`, if present, has the machine setup and is never committed. The assembly, namespace and mod ID remain `DrivenRides`.

## Layout

- `Core/`: pure C#, netstandard2.1. No Unity and no game types. Builds and tests on any machine with `dotnet test`.
- `tests/`: xUnit tests for Core and selected game adapters with narrow API doubles. For full validation, run `DR_TRAFFIC_SEEDS=500 dotnet test tests -c Release`; this enables the full traffic regression budgets and sweeps. The timing benchmark should run without concurrent builds.
- `unity/DrivenRides/`: the mod folder for the official SDK (`Assets/Mods/DrivenRides` once linked). Game adapters, Harmony patches and the runtime live here, because the SDK compiles this folder against the game DLLs.
- `unity/BuildEditor/`: the batch-mode build entry point, linked into the SDK's `Assets/Editor`.
- `tools/`: build, install, park and log scripts. On Windows, `tools/build-mod.sh` reuses one imported SDK for all checkouts (README, "Building"); don't set up another SDK copy or edit the shared one.
- `CHECKS.md`: the in-game checklist for the current milestone.

## Local fallback testing

When the Windows PC is unavailable, agents can manually launch the isolated Mac rig described in `tools/agent-tests/MAC.md`. It uses port 28330 and its own `agentmac` ownership lock. Acquire ownership before starting or changing its world, use only disposable FT saves, then stop and release after testing. There is no schedule or automatic failover. Verify the installed mod snapshot before claiming a code change was tested.

## Rules

- Never commit game DLLs, decompiled game code, Harmony binaries or save files. The build fetches Harmony from NuGet with a pinned checksum.
- Core decides, the game only shows. Keep game calls in thin adapters.
- No code comments. Fix the problem, or open an issue, instead of leaving an excuse in the code. `CommentBanTests` fails on any comment that is not a directive or listed in `docs/comment-excuses.md`.
- No new markdown files unless Peter explicitly asks for one (a plan or a review); put status in the PR description or the issue. `MarkdownBanTests` (`tools/check-md-ban.sh`) fails on any `.md`/`.mdx` path not on `origin/main`; only Peter's `docs-approved` PR label lifts it.
- Each Harmony patch logs one `Active` or `Not active` line at startup, with the method name.
- The mod writes nothing into saves. A ride is never saved; keep it that way or version a schema first.
- During a ride the clock runs at a third of its speed; Skip charges vanilla's time for the rest of the way. Every failure must end the ride the vanilla way or cancel it cleanly.
- Mark evidence in the README as checked (seen in game), pending or unverified. Code reading is not a check.
- Neutral names: no references to any YouTube series or personal saves in shipped files.
