# Realm of Five Winds v2 rollout

This is a breaking change for legacy game clients. Coordinate a maintenance window with the Unity release. Old write routes, including direct LP and score updates, are removed.

1. Back up the game database and rehearse the upgrade on an isolated copy. Check duplicate names, existing Stats and Auto tables, and accounts with missing passwords. Stop legacy writes.
2. Run AutoCoop.sql and SteamMigration.sql against the ROFW database only. Do not apply these scripts to the SGS catalog.
3. Supply ConnectionStrings__RofwDatabase through the secret store. From the API publish directory run `dotnet SGSClient.Api.dll --rofw-migrate-passwords` under a migration identity. Check password hashes and clearing of legacy passwords before restarting. Accounts without a usable legacy password require recovery.
4. Use a separate runtime identity without read access to legacy passwords or rights to settle ranked runs or modify Players.LP. Registration still inserts an empty legacy password. Retain the normal SGS and Azure AD configuration. Require HTTPS, forward the original scheme from a trusted proxy and keep Authorization headers and login bodies out of logs.
5. Verify GET /api/rofw/health, anonymous GET /api/rofw/v2/session (401), login, session resume and logout. Both /api/rofw/v2 and /rofw/v2 are supported. Retire direct database access by older clients.

Ranked submissions return 202 pending independent verification. Never approve a client report solely from its contents. A separate operator may run `dotnet SGSClient.Api.dll rofw-review RUN_ID reject` or `dotnet SGSClient.Api.dll rofw-review RUN_ID approve WINS RISK FRACTIONS` with independently verified results. RISK is true or false. No automatic verifier is included.
