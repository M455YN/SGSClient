# Realm of Five Winds v2 rollout

This is a breaking change for legacy game clients. Coordinate a maintenance window with the Unity release. Old write routes, including direct LP and score updates, are removed.

1. Back up the game database and rehearse the upgrade on an isolated copy. Check duplicate names, existing Stats and Auto tables, and accounts with missing passwords. Stop legacy writes.
2. Run AutoCoop.sql, SteamMigration.sql and then AutoSettlement.sql against the ROFW database only. Do not apply these scripts to the SGS catalog.
3. Supply ConnectionStrings__RofwDatabase through the secret store. From the API publish directory run `dotnet SGSClient.Api.dll --rofw-migrate-passwords` under a migration identity. Check password hashes and clearing of legacy passwords before restarting. Accounts without a usable legacy password require recovery.
4. Use a separate runtime identity without read access to legacy passwords or direct UPDATE rights on Players.LP, LpBefore, LpAfter or Reviewed. Registration still inserts an empty legacy password. Retain the normal SGS and Azure AD configuration. Require HTTPS, forward the original scheme from a trusted proxy and keep Authorization headers and login bodies out of logs.
5. Verify GET /api/rofw/health, anonymous GET /api/rofw/v2/session (401), login, session resume and logout. Both /api/rofw/v2 and /rofw/v2 are supported. Retire direct database access by older clients.

## Upgrading an existing v2 deployment

Apply AutoSettlement.sql before publishing the API. Keep the existing game data and do not rerun password migration. The runtime identity needs EXECUTE on dbo.RofwSettleRun and permission to insert ShopSeed and update RoundLog and ReviewReason in dbo.RankedRuns. Verify these permissions with the deployment identity. Never grant them to game clients. The API calls the procedure inside the submission transaction. A server rollback can leave these nullable columns and the procedure in place.

Start returns a stable shopSeed per run. Submit echoes it and adds roundLog with one ASCII character per battle, starting at A plus four times the number of rows won plus the number lost. A and F denote draws (0–0 and 1–1). Both count as victories. The API checks row counts, lives including bonuses after rounds 2 and 7, risk, termination, duration and the submitted totals. This detects inconsistent reports but cannot prove a client actually played a plausible sequence. Do not treat the seed as a secret or this check as authoritative combat replay.

- HTTP 200 confirms settlement. lpBefore and lpAfter describe the match. currentLp refreshes the profile even on a late retry. The client never supplies LP.
- HTTP 202 means held for review. Legacy reports and pre-upgrade saves without complete history stay in this path. No backfill. Inspect ReviewReason and review these in order. A held report does not freeze later clean games. Manual settlement uses the balance at review time.
- HTTP 409 means the run belongs to another account, is unknown or has conflicting results. Replaying a matching report never pays twice.

A separate operator may run `dotnet SGSClient.Api.dll rofw-review RUN_ID reject` or `dotnet SGSClient.Api.dll rofw-review RUN_ID approve WINS RISK FRACTIONS` with independently verified results. RISK is true or false.
