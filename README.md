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

The windows follow the Windows light or dark setting. While Update or Commit runs, a bar shows how much of the data is done. When lore has been through all of it, it still has to send and save the rest, which it doesn't report on: the window then says **Finishing…** and counts the time. What lore says along the way is under **Details**; it opens by itself when something fails.

## Requirements

- Windows 10 or 11, with the .NET 10 Desktop Runtime.
- The Lore CLI (`lore.exe`). FlexLore looks in `%USERPROFILE%\bin` (where Epic's install script puts it), then on `PATH`.
- A Lore server for commit, update and history.

## Starting the server

When a repository's server is on this PC (its remote is `lore://127.0.0.1:…` or `lore://localhost:…`) and isn't running, FlexLore starts it before any Lore operation. It runs `loreserver.exe` (from `%USERPROFILE%\bin` or `PATH`) with the config folder named by `LORE_CONFIG_PATH`, in the background with no window. The server keeps running after FlexLore closes.

Set `LORE_CONFIG_PATH` once, to the folder you would pass to `loreserver.exe --config`:

```powershell
[Environment]::SetEnvironmentVariable('LORE_CONFIG_PATH', 'C:\LoreServer\config', 'User')
```

To have it running from the moment you sign in, put a shortcut to `FlexLore.exe --start-server` in your Startup folder (`shell:startup`). It starts the server in the background, or does nothing if it is running already.

To stop the server, run `FlexLore.exe --stop-server`. It sends the server Ctrl+C, as pressing it in the server's window would, so the server saves its store before it closes. Ending `loreserver.exe` in Task Manager doesn't give it that chance.

A server on another PC is left alone.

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
FlexLore --start-server
FlexLore --stop-server
```

`<path>` can be any file or folder inside a Lore repository. FlexLore finds the repository by looking for `.lore` in that folder and the folders above it.

## Limitations

- Lore has no command that lists every file in a revision, so the repo browser shows the files on disk. Files deleted on disk but still tracked are listed too, so they can be brought back. Files deleted in an earlier commit are not shown.
- Get Revision overwrites the file on disk, which Lore then sees as a local change. Lore has no per-file "update to revision" like `svn update -r`.
