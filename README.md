# FlexLore

A TortoiseSVN-style Windows front end for [Lore](https://github.com/EpicGames/lore), Epic's open-source version control system.

Right-click in Explorer and pick **Lore**:

- **Commit...** lists the changed files under the clicked folder. Tick the ones you want, write a message, and FlexLore stages them, commits, and pushes to the server.
- **Update** syncs the repository to the latest revision (`lore sync`).
- **Repo-browser** shows folders, files and the history of the selected file. The windows say "version" for a Lore revision:
  - **Use this version** puts the selected version of the file on disk. Commit it to make it the latest again, or use **Restore latest**.
  - **View** opens a read-only copy of that version without touching your file.
  - **Save as...** writes that version to another file.
  - The **On PC** column ticks the version your file currently matches.

FlexLore is a thin layer over the `lore` command line (`lore -j` JSON output). It keeps no state of its own.

The windows follow the Windows light or dark setting. While Update or Commit runs, lore's own output is under **Details**; it opens by itself when something fails.

## Requirements

- Windows 10 or 11, with the .NET 10 Desktop Runtime.
- The Lore CLI (`lore.exe`). FlexLore looks in `%USERPROFILE%\bin` (where Epic's install script puts it), then on `PATH`.
- A running Lore server for commit, update and history.

## Build

```powershell
dotnet publish src\FlexLore\FlexLore.csproj -c Release -o dist
```

Close any open FlexLore windows first, or the build cannot replace `FlexLore.exe`.

## Add or remove the Explorer menu

```powershell
dist\FlexLore.exe --register
```

```powershell
dist\FlexLore.exe --unregister
```

The menu is registered for the current user only (no admin rights). It points at wherever `FlexLore.exe` was when you registered it. On Windows 11 it appears in the classic menu (**Show more options**).

## Command line

```
FlexLore commit <path>
FlexLore update <path>
FlexLore browse <path>
```

`<path>` can be any file or folder inside a Lore repository. FlexLore finds the repository by looking for `.lore` in that folder and the folders above it.

## Limitations

- Lore has no command that lists every file in a revision, so the repo browser shows the files on disk. Files deleted on disk but still tracked are listed too, so they can be brought back. Files deleted in an earlier commit are not shown.
- Get Revision overwrites the file on disk, which Lore then sees as a local change. Lore has no per-file "update to revision" like `svn update -r`.
