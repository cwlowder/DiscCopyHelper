# Disc Copy Helper

A Windows program that copies the photos and videos off old CDs and DVDs into named folders,
skips duplicates, keeps a backup and lets you look through everything. It is built for
someone who doesn't want to think about files: big buttons, plain words, and problems
reported to whoever helps them.

> **Disclaimer:** this repository was generated using AI (Claude Code), including the code,
> tests and documentation. Review it before relying on it, and keep your original discs until
> you have checked your copies. It comes with no warranty; see the [license](LICENSE).

![The main window with a disc ready to copy](docs/screenshots/copy.png)

## Features
- **One button to copy a disc.** Name it while previewing its pictures. The folder is named
  like `2008-07-04 Lake trip`, using the earliest camera date on the disc, else the earliest
  file date (film scans have no camera date), else today.
- **Skips what you already have.** Only identical files are skipped; a resized or re-saved copy
  is kept. Matching second copies on one disc (`DCIM` and `Pictures`) are checked, not copied
  twice. A disc copied before is recognized when inserted. Nothing is written to the disc.
- **Backup.** A second copy of everything, ideally on another drive. After a copy, a green
  message says the disc is safe to put away only once every file is saved and has a matching
  backup copy. It is withheld if the disc may hold media in a format that isn't copied
  (files under 10 KB are ignored).
- **Review, delete, rotate.** Deleting is undoable until you empty the deleted pictures.
- **Search.** Find folders and pictures by name on **My pictures** (Ctrl+F).
- **Two disc drives.** Pick one from a list; **Eject** opens only that one.
- **Several drives.** Picture folders are filled in order, moving on when one is full.

## Screenshots
| Name the disc | Finished |
| --- | --- |
| ![Naming a disc](docs/screenshots/naming.png) | ![Copy finished](docs/screenshots/finished.png) |
| **Review** | **My pictures** |
| ![Reviewing pictures](docs/screenshots/review.png) | ![Folders of pictures](docs/screenshots/my-pictures.png) |
| **Where to save** | **Deleted** |
| ![Choosing folders and backup](docs/screenshots/where-to-save.png) | ![Deleted pictures](docs/screenshots/deleted.png) |

<sub>Taken on Windows 11 with made-up pictures, using `tools/screenshot-demo.ps1`.</sub>

## Building
Needs the .NET 8 SDK, on Windows or Linux. The program targets .NET Framework 4.8, which
Windows 10 and 11 normally include.

    dotnet build src -c Release     # src/bin/Release/net48/DiscCopyHelper.exe
    dotnet run --project tests

To change the icon, edit `src/make_icon.py` and run it (needs Pillow).

**Versions** come from git tags, so clone the repository rather than downloading a zip.

## Releases and updates
To release, first rename the "Unreleased" heading in `CHANGELOG.md` to the version number; the
update window shows that section to the user. Then push a new version tag from `main` and approve the run under the repository's
**Actions** tab:

    git tag -a v1.2.3 -m "What changed"
    git push origin v1.2.3

`.github/workflows/release.yml` runs the tests, builds, signs the `.exe` and publishes a GitHub
release. Never move or reuse a published tag: installed copies only notice a higher number.

Installed copies ask GitHub for the latest release when they start, and from
**Help > Check for updates**. They offer **Update** or **Skip**, never during a copy, and install only
a release signed with the matching key, whose version is the one announced. `report.config`,
settings and pictures are untouched.

**If you fork this**, change the addresses and public key in `src/Updater.cs` and
`release/public-key.pem`. Make a key with `openssl genrsa -out key.pem 3072`, keep it out of the
repository, and store it as the `SIGNING_KEY` secret of an environment named `release`, limited to
`v*` tags with a required reviewer. Keep a backup: GitHub never shows a secret again.

## Installing
Copy `DiscCopyHelper.exe` to the Desktop and double-click it. The file is unsigned, so Windows
may show "Windows protected your PC": press "More info", then "Run anyway".

For a USB installer with shortcuts, build first, then either run
`sudo bash dist/make-usb.sh /dev/sdX` on Linux (**this erases the stick**), or copy by hand:

    USB:\INSTALL (double-click me).bat     from installer/
    USB:\READ ME.txt                       from installer/
    USB:\files\install.ps1                 from installer/
    USB:\files\DiscCopyHelper.exe          from your build
    USB:\files\report.config               optional, to receive reports (below)

## Using it
1. **Where to save**: "Use all my drives", or add a folder. Choose a backup drive if possible.
   You are asked whether to copy everything already saved to it. Anything skipped or missed
   is backed up at the end of the next disc. It can't be a picture folder, or be inside one.
2. **Copy a disc**: insert a disc, press the big button, type a name. "See duplicates"
   afterwards lists each skipped file beside the kept one.
3. **My pictures**: double-click anything to open it. "Rename folder" also renames the backup.

The **Help** menu has a tutorial (F1, also shown on first run) and the list of error codes.

**Scratched discs.** If nothing can be read for 20 seconds, **Skip this picture** appears, and the
rest of the disc is still copied. The drive may take a while to let go of a skipped picture; its own
eject button hurries it. **Stop copying** works even while a picture is stuck. A disc with skipped
pictures is not marked as copied, so copying it again tries them. What happened with a stuck file
is noted in the problem log and, if reports are set up, sent automatically, to help find out why
some drives take so long.

**Finishing a disc.** If a copy is stopped, has skipped files, or the program closes partway, putting
the disc back says how much was copied. **Copy this disc** then gets the rest into the same folder,
without asking for a name or rereading what is saved. Files that gave trouble are tried last.

**Deleting.** **Review these pictures** (after a copy) shows the current picture beside a grid
of the batch: K keeps, D deletes. On **My pictures**, right-click or press Del. Deleted files
move to `Deleted pictures` in the same picture folder. Ctrl+Z or the **Deleted** tab restores
them, and re-inserting the disc does not copy them again unless you say yes when asked.
**File > Empty deleted pictures** removes them for good. Backup copies are kept.

**Editing.** Rotate and Mirror keep the untouched file in "Original pictures";
"Put the original back" undoes them.

**Videos.** DVD movies are saved unconverted in a `VIDEO_TS` folder, which VLC plays.
Copy-protected movies are not supported.

## Error and feedback reports (optional)
**Out of the box nothing is sent.** Problems are shown and logged, and
**Help > Report a problem or idea** saves a text file to the Desktop.

To have reports sent to you, copy `report.config.example` to `report.config` and fill it in.
Git ignores it, and it is never built into the program.

| Line | Meaning |
| --- | --- |
| `url=` | Where to POST reports. Empty turns sending off. Use `https`. |
| `token=` | Optional. Sent as `Authorization: Bearer <token>`. |

The installer copies `report.config` from its `files` folder to
`%LOCALAPPDATA%\DiscCopyHelper\report.config`; `make-usb.sh` puts it there for you. You can also
create or edit that file by hand, then reopen the program. Installing without one leaves an
existing file alone.

> **The token is not secret from anyone who has the installer or uses the computer.** It is
> plain text. Give it permission to add reports and nothing else, limit the rate on your
> server, and don't share an installer that has your `report.config` in it.

Each report is one JSON object. Any `2xx` answer counts as received; otherwise it is kept and
retried later (the newest 50 are kept).

- Every report: `app`, `version`, `built`, `type`, `report_id`, `computer_id` (random, not the
  computer's name), `created_utc`, `created_local`, `windows`.
- `"type": "error"`: `summary`, `context`, `problem_count`, `codes`, and `problems` (each with
  `code`, `message`, `time_utc`, `about`, `exception_type`, `exception`).
- `"type": "feedback"`: `kind`, `message`, `details`.

**Privacy:** reports can include file names, folder paths, drive information and the recent
problem log. Tell the person using your build.

## When something goes wrong
Real faults show a `DCH-` code with a Copy button (and send a report, if set up). Everyday
situations (no disc, drive unplugged, no room) are plain warnings with no code or report.
All are logged to `%LOCALAPPDATA%\DiscCopyHelper\problems.txt`. The codes are listed in
`src/Errors.cs`.

## License
[MIT](LICENSE)
