# Upgrading Daxora ETL

Every new version backs up the platform automatically on its first start, and an older version refuses to start on data a newer one has used. This checklist is the safe way to upgrade, and to roll back if you need to.

## Before you start

1. **Read the release notes** in `README.md` (newest section first).
2. **Take a backup** you keep outside the server, in addition to the automatic one:
   - Admin › Backup › **Download backup**, or on the server:
     `DataEngineering.Web.exe --contentRoot C:\BI\DataEngineering\web --backup D:\Backups\dataforge-before-upgrade.zip`
     (add `--with-uploads` to include uploaded files).
   - **SQL Server metadata store:** also take a normal database backup:
     `BACKUP DATABASE [BI_NextGen_Metadata] TO DISK = N'D:\Backups\BI_NextGen_Metadata-before-upgrade.bak' WITH COPY_ONLY;`
   - The backup contains the keys that decrypt stored connection passwords. Store it like a password-vault export.
3. **Pick a quiet time.** Runs in progress are rolled back when the service stops and run again afterwards. Streaming pipelines continue on their own after the upgrade.

## Upgrade

4. Stop the Daxora ETL web service **on every web server**. Different versions must not run side by side; Needs attention warns if they do.
5. Run `PUBLISH.cmd` with the new version, then `deploy\windows\install-web.ps1` as before. It writes its own backup to `<data folder>\backups\installer-….zip` before replacing anything, and stops if the backup fails.
6. Start the service on **one** server and check its log for:
   `Upgraded from 1.41.0 to 1.42.0. Backup taken first: <data folder>\backups\pre-upgrade-….zip`
7. Check that it works:
   - `https://<server>/healthz` answers;
   - sign in; **Needs attention** shows nothing new;
   - **Admin › Runtime Settings › Web servers** shows the new version;
   - open a connection and press **Test** (this proves stored passwords still decrypt);
   - **Run now** on one small pipeline.
8. Start the other web servers. Update Runtime agents with the new agent package (Admin › Runtime Settings › Add an agent, or copy the new agent files and restart the agent service).

## Roll back

If the new version misbehaves:

1. Stop the service on every web server.
2. Reinstall the **previous** version's files (keep `appsettings.Production.json`).
3. Restore the data as it was before the upgrade:
   - **File metadata store:** move the current data folder aside, create an empty one at the same path, and unzip `backups\pre-upgrade-<old>-to-<new>-….zip` (or your own backup) into it.
   - **SQL Server metadata store:** restore the database backup from step 2 (`RESTORE DATABASE … WITH REPLACE`). Without one: create an empty metadata database, unzip the backup into the data folder (its `metadata\*.json` and `keys\*.xml` are imported on first start), and start.
4. Start one server and check its log and Admin › Backup. The previous version starts normally on the restored data.

Only if you are sure the data was not changed by the newer version can you start the older version without restoring: set `DataEngineering:AllowDowngrade` to `true` for that start, and remove it afterwards.

## Settings that affect upgrades

| Setting | Default | Meaning |
|---|---|---|
| `DataEngineering:AllowDowngrade` | `false` | Start an older version on data a newer one used. Only for a rollback you have checked. |
| `DataEngineering:SkipUpgradeBackup` | `false` | Skip the automatic pre-upgrade backup, for example when the disk is too small and you took one yourself. |
| `DataEngineering:KeysInFolder` | `false` | SQL metadata store only: keep the encryption keys in the keys folder instead of the database. |

The latest five automatic pre-upgrade backups are kept in `<data folder>\backups`.

## 1.46

* Sign-in cookies are now sent over HTTPS only outside development. If users reach Daxora ETL by plain `http://` (no TLS
  at the server or a proxy in front of it), add `"DataEngineering": { "RequireHttps": false }` to the configuration, or
  better, put TLS in front. The sign-in page explains this when it applies.
