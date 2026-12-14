# Deploy notes: profiles and role-based access

Merging to `master` deploys to production and applies migrations. Merge only at the two
release points in `TASKS.md`.

## Release A: tasks 1 and 2

Staff see no change. The `AddClinicProfiles` migration gives every current therapist a
profile with no PIN.

1. **Generate the support key** and save it in your password manager. In PowerShell, this
   copies a new key to the clipboard:

   ```powershell
   $b = New-Object byte[] 32; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b); [Convert]::ToBase64String($b) | Set-Clipboard
   ```

2. **Set it on Railway:** the API service, Variables, `PHYSIOLINK_SUPPORT_KEY`. Not on the
   admin panel. At least 32 characters; a shorter one counts as not set and logs a warning.
3. **Merge to `master`** and wait for the deploy.
4. **Create an owner for every clinic** (below). Give each owner their temporary password
   **by phone**, never in a text message.
5. **Check:** `list` shows an owner with "temporary password" under every clinic.

The passwords can't be used until Release B, when the Management sign-in exists.

## Creating an owner, or resetting their password

From the repo root. The script asks for the support key.

```powershell
powershell -ExecutionPolicy Bypass -File Backend/Scripts/support_owner.ps1 list
```

```powershell
powershell -ExecutionPolicy Bypass -File Backend/Scripts/support_owner.ps1 create -ClinicId <clinic id> -Name "<owner's name>"
```

```powershell
powershell -ExecutionPolicy Bypass -File Backend/Scripts/support_owner.ps1 reset -ProfileId <profile id>
```

The script makes up the temporary password and shows it once.

**Before a reset, confirm who is calling**: ring the owner back on the number you already
have for them. A reset also clears a lockout and signs the owner out everywhere.

## The support endpoints

`api/internal/support`, opened by the `X-PhysioLink-Support-Key` header.

- The key reaches **every** clinic. Keep it only in the password manager and on Railway.
- **Switch them off** by removing `PHYSIOLINK_SUPPORT_KEY` from Railway: they then answer
  404. Do this whenever you don't expect to need them, and set the key again when you do.
- If the key may have leaked, replace it on Railway, then run `list` and look for owners
  you didn't create.
- 10 calls a minute. Every call is logged with ids only, starting with "Support".

## Release B: tasks 3 to 7

Merge outside clinic hours: therapists can't work until steps 5 and 6 are done.

**Before merging**

1. Every clinic has an owner profile (`list`, above) and its owner has the temporary password.
2. **Give the admin panel a place for its cookie keys.** Without it every redeploy signs everyone
   out, "Keep me signed in" included. On Railway, on the **admin panel** service (not the API):
   add a Volume with mount path `/data`, then add this variable:

   ```
   DATA_PROTECTION_KEYS_PATH=/data/keys
   ```

   With a volume, Railway stops the old panel before starting the new one (a few seconds of
   downtime per deploy) and allows one replica only. The keys are stored unencrypted on the
   volume, and ASP.NET logs a warning saying so. If the volume is lost, everyone signs in
   once more; nothing else is lost.
3. Tell every clinic they will have to **sign in again**, once. Patients stay signed in.

**Merge.** The deploy applies the `AddAuthSessions` migration.

**After**

4. The admin panel's log must not say `DATA_PROTECTION_KEYS_PATH is not set`.
5. Each owner: clinic login, Management, choose their own password, then Settings, Security:
   **Set PIN** for each therapist and tell them in person.
6. Each therapist unlocks once and chooses their own PIN.
7. Redeploy the admin panel once and reload: you should still be signed in.
