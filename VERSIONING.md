# Versioning and updates

Clipard updates itself from GitHub. The repository is
[PollardDev/Clipard](https://github.com/PollardDev/Clipard).

## Where the numbers live

| Place | What it holds | Who changes it |
| --- | --- | --- |
| `src/Clipard.Core/AppInfo.cs` (`Version`) | the version the running app reports | developer, with `version.txt` |
| `version.txt` (repo root, `main`) | the newest published version, one line | developer, with `AppInfo.Version` |
| Git tag `vX.Y.Z` + GitHub release | the downloadable build for that version | CI on tag push |

Both numbers must match. The release workflow refuses to publish when the
tag and `version.txt` disagree.

## How the app checks

1. On start (and from the About page) the app downloads
   `https://raw.githubusercontent.com/PollardDev/Clipard/main/version.txt`.
2. It compares that number with `AppInfo.Version`
   (`UpdateService.CompareVersions`, segment by segment).
3. If the repository number is higher, the sidebar footer shows an
   **Update** button and the About page shows the new version.
4. Clicking Update downloads
   `https://github.com/PollardDev/Clipard/releases/latest/download/Clipard.zip`,
   extracts it to `%TEMP%\ClipardUpdate`, and starts the same exe in
   `--clipard-update` helper mode.
5. The helper waits for the app to exit, deletes the old app files, copies
   the new ones in, removes the staging folder (no copy of the old version
   is kept) and relaunches Clipard.

No repository, no internet, or no release yet all mean "no update news":
the check stays silent and never blocks the app.

## Publishing a new version

1. Change `AppInfo.Version` and `version.txt` to the same new number
   (for example `0.2.0`), commit and push to `main`.
2. Tag the commit and push the tag:

   ```
   git tag v0.2.0
   git push origin v0.2.0
   ```

3. The `Release` workflow builds, packages `Clipard.zip` and creates the
   GitHub release. Every running app now sees the higher `version.txt`
   and offers the update.

The release asset must be named `Clipard.zip` because the app uses
GitHub's `releases/latest/download/Clipard.zip` shortcut, which always
points at the newest release.

## Notes

- The repository is public so the app can check and download without a
  GitHub login.
- User settings and clips are in `%LOCALAPPDATA%\Clipard` and the output
  folder, so updates never touch them.
- The app replaces the folder it runs from. Run it from an installed
  folder, not straight out of `bin\Release`, when testing a real update.
