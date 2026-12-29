# DrivePrep for Windows

A free Windows app for DITs that prepares external drives for camera footage. It has the same features as
[DrivePrep for Mac](https://github.com/shakedex/DrivePrep). Don't add others unless asked.

See [docs/design.md](docs/design.md) for the design and [DEVELOPMENT.md](DEVELOPMENT.md) for building, testing and code
conventions.

## Safety

- Run the app, the demo and the tests only on a machine that is marked for testing. Never weaken that check.
- Only drives listed in that machine's mark may be used for checks on physical drives.
- Only `PrepKit.Disk` may modify a drive. Never weaken `SweepTests`.
- Never touch a protected drive. Read the list from disk before every action. If it can't be read, every drive is protected.
- Identify drives by serial, partitions and volumes, never by name, letter or number. When in doubt, refuse.
- Errors in the erase path, the protected list or the folder template must stop the operation.
- Never delete user data. Only the speed test file may be removed, by its exact name.
- Report a drive as ready only after reading it again and comparing it with the request.
- Never overwrite a saved file that can't be read.
- Never select a drive automatically, or call one empty unless all of it was read.
- Never install an update without asking, or while a drive is busy.

## Interface

- One table with a row per drive, and a toolbar that acts on the selected drives.
- Never hide a drive or a volume.
- Standard Windows controls, short labels, no explanatory text.
- Use colour only when it carries meaning.

## Repository

- Code, documentation, commits and issues are public. Never include details of private computers, networks or accounts.
- Keep wording short and professional. Open an issue only for a bug or a planned change.
