# Operations scripts

Helpers used to run the live Windows server from the development Mac. See `../../notes.md`, sections 5 to 7.
Paths (`C:\Users\Vancy\rbx`, `/Users/maidar/PROJECTS/ecs/roblox-source`, the SSH target) are hard-coded: edit them
for another setup. No script contains a password; they read it from `start-rbx.ps1` on the server.

| Script | Runs on | What it does |
|---|---|---|
| `deploy.sh <tag> <files>` | Mac | copy API files, back up, build, roll back on failure, restart |
| `test.sh [Class]`, `testrun.ps1` | Mac / server | API tests against `rbx_test` (both go together) |
| `sql.sh file.sql`, `sql.ps1` | Mac / server | run SQL on the live database |
| `who.ps1` | server | last log line of each running RyzonRCC game server |
| `cplog.ps1` | server | readable copy of `api.log` |
| `db-backup-windows.ps1` | server | dump the live database to `rbx\db-backups` |
| `start-rbx.example.ps1`, `stop-rbx.ps1` | server | start (add the password) and stop |
| `add-infinite-yield.py <source> <place> <out> <record.json>` | Mac | add the owner-only Infinite Yield script to Test game 2 |

The only game server is RyzonRCC (`../../RyzonRCC`): the API starts its Release build for every game job (`Rcc:Root`).
