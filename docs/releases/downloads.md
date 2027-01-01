Standalone builds of ahistory @VERSION@. No .NET installation is required.

| Platform | Download |
|---|---|
| Windows | `ahistory-@VERSION@-win-x64.zip` |
| Linux | `ahistory-@VERSION@-linux-x64.tar.gz` |
| macOS (Apple silicon) | `ahistory-@VERSION@-osx-arm64.tar.gz` |
| macOS (Intel) | `ahistory-@VERSION@-osx-x64.tar.gz` |
| Web version | `docker pull jncchds/ahistory:@VERSION@` |

Each platform is built and tested on its own, so one that is not in the files below may still be on
its way.

**These builds are unsigned.** Windows SmartScreen will warn, and macOS will refuse to open them until
you allow it in System Settings → Privacy & Security. Signing needs certificates this project does not
have.

Run `Archive.Desktop` for the app, or `Archive.Cli` for the command line. Your archive is a `.db` file
plus a media folder beside it; nothing leaves your machine.
