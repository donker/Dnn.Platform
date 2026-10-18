# PostgresDataProvider

PostgreSQL data provider for DNN Platform 10+.

## Components

- Assembly: `DotNetNuke.Data.PostgreSql` (`PostgresDataProvider`, `PostgresDatabaseConnectionProvider`, `PostgresMembershipProvider`)
- Scripts in this folder (extension `.PostgresDataProvider` or `.sql` for membership)
- Module scripts: same basename as Sql scripts, extension `.PostgresDataProvider`, colocated with Sql scripts

## Object qualifier

Not supported. `{objectQualifier}` is stripped; `PostgresDataProvider.ObjectQualifier` is always empty.

## Dev server (current)

| Setting | Value |
|---------|-------|
| Host | `10.211.55.2:5432` |
| Admin | `admin` / `superpassword` (db `postgres`) |
| App DB | `dnn_platform_pg` / `dnn_pg` / `dnnpassword` |
| Site | `http://www.dotnetnuke-pg.local` → `D:\Websites\www.dotnetnuke-pg.local\www` |

## Reset database + membership

```powershell
dotnet run --project D:\DNN\Build\Tools\PgInit\PgInit.csproj -c Release
```

## Deploy site from Install zip

```powershell
.\Build\Tools\Deploy-PostgresDevSite.ps1 -InstallZip D:\DNN\Artifacts\DNN_Platform_10.4.0_Install.zip -SitePath D:\Websites\www.dotnetnuke-pg.local\www
```

Then ensure IIS binding + hosts entry for `www.dotnetnuke-pg.local`.

## Script status

- `InstallCommon.sql` / `InstallMembership.sql` — hand-authored; verified against PG 17
- `DotNetNuke.Schema.PostgresDataProvider` — tables converted from SQL Server rollup (~128 tables apply successfully); stored procedures/functions still need PL/pgSQL ports (see `DotNetNuke.Schema.Full.PostgresDataProvider` for mechanical draft)
- `DotNetNuke.Data.PostgresDataProvider` + `10.x` + module scripts — mechanical transpile via `Build\Tools\Transpile-SqlToPostgres.ps1`; expect further hand-fix for TOP/MERGE/TVP/CHARINDEX/procs

Until PL/pgSQL ports of core procedures exist, Install Wizard will not complete a full product install. Membership + table schema + C# provider stack are in place for iterative development.
