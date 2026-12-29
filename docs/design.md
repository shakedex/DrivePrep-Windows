# Design

DrivePrep for Windows prepares external drives for camera footage: format, name, turn off indexing, create folders,
test the speed, protect, mount and eject. It has the same features as [DrivePrep for Mac](https://github.com/shakedex/DrivePrep).
The exceptions are listed under [Differences from the Mac app](#differences-from-the-mac-app).

## Principles

- A protected drive is never erased, renamed, written to, tested, mounted or ejected.
- When a drive can't be identified with certainty, the operation is refused.
- A drive is reported as *Empty* or *Ready* only after all of it was read.
- The app never selects a drive on its own.

## Architecture

| Project | Responsibility | Can modify a drive |
| --- | --- | --- |
| `PrepKit` | Reading and identifying drives, protected list, folders, speed test, eject | Only its own files, and eject |
| `PrepKit.Disk` | Clearing, partitioning, formatting, labels, drive letters, indexing | Yes, the only project that can |
| `DrivePrep.Helper` | Elevated process that runs `PrepKit.Disk` | Through `PrepKit.Disk` |
| `DrivePrep.Model` | Window state and logic, independent of the UI | No |
| `DrivePrep` | WinUI window, updates, notifications | No |

The app uses .NET 11, C# 15 and WinUI 3, unpackaged and self-contained. It supports Windows 11 on x64.

### Privileges

The window runs without administrator rights. Operations that need them run in a separate helper process, so a bug in
the window can't erase a drive. Windows asks for permission once per action, however many drives are selected.

| In the window | In the helper |
| --- | --- |
| Read, folders, speed test, remove test file, eject, protect | Format, rename, mount, indexing |

The helper:

- Starts for one action and exits when it is done.
- Communicates over a randomly named pipe with a single connection. Each side verifies the other process.
- Accepts a fixed set of typed requests. None of them can skip a check.
- Reads the drive and the protected list itself and doesn't rely on what the window sends.
- Refuses any disk the running Windows uses.
- Finishes the drives it has started if the window closes, and starts no others.

## Listing drives

The window opens disks without read or write access, only to query them.

| Disk | Listed |
| --- | --- |
| USB | Yes |
| NVMe over Thunderbolt or USB4 | Yes, when Windows reports it as removable and external, and its parent device as external |
| Internal, or not provably external | No |
| Virtual disk, storage pool, RAID, network drive | No |
| Any disk used by the running Windows | No |

Reading each drive has a 10-second limit, so an unresponsive drive doesn't block the others. Offline and read-only drives
are listed, but can only be protected or ejected.

### Unreadable drives

Windows offers to format drives it can't read, including drives formatted on a Mac. DrivePrep never presents such a drive
as blank.

| Content | Format column | Used column |
| --- | --- | --- |
| APFS, Mac OS Extended, Linux, dynamic disk | Name of the format | Unread |
| Locked BitLocker volume | BitLocker | Unread |
| Unrecognised partition | Unknown | Unread |
| No partition table | None | Unread |
| Empty partition table | None | No volumes |

All of these drives can be formatted.

### Empty drives

A volume counts as empty when less than 100 MB is used. A new NTFS volume can use more than that, so above 100 MB it
counts as empty only if a search finds no files.

## Identifying drives

A drive is identified by its serial number, size, partition IDs and volume serials. Its name, letter and disk number are
never used. IDs that different drives can share are ignored: all-zero IDs, an MBR signature of 0, and the serial of an EFI
volume.

A selection belongs to one connection. Unplugging a drive or changing the card in a reader ends it.

The protected list is stored once per computer, because permission can be given with another user's account. The helper only
reads it. If the list can't be read, all drives are treated as protected and the file isn't overwritten.

## Verification before each action

1. The drive is read again and must still qualify for the list.
2. Its identity must match the selected drive.
3. It must not be in the protected list, which is read again from disk.
4. Before a format, no more than 100 MB may have been added since the drive was shown.

The helper also confirms that the drive has stayed connected since the user clicked, and checks the disk's identity again
before every change.

## Formatting

1. Verify the drive as described above.
2. Lock all volumes. If one is in use, stop without changing anything. If a lock had to wait, verify the drive again.
3. Clear the disk and confirm that no partitions remain.
4. Create a GPT partition table with one partition and no drive letter.
5. Format as exFAT or NTFS.
6. Assign a drive letter that is free for both the user and the system.
7. Turn off indexing (NTFS) and create folders, if selected.
8. Read the drive again and compare it with the request. Only then is it *Ready*.

If a step fails and the drive is unchanged, the status is *Couldn't erase*. Otherwise it is *Not finished*.

Files are always written through the volume ID, never through a drive letter, so nothing can end up on another drive.

## Ejecting

Windows ejects a USB device with every drive on it. If another drive in the same enclosure is protected, busy or not
selected, the eject is refused. A card is ejected without its reader.

## Differences from the Mac app

| Difference | Reason |
| --- | --- |
| Formats are exFAT and NTFS | Windows can't create APFS or Mac OS Extended |
| Mac drives show as *Unread* | Windows can't read them |
| Indexing Off replaces Spotlight Off, on NTFS only | Windows indexing settings exist only on NTFS |
| Format, rename, mount and indexing ask for permission | Windows requires administrator rights |
| An ejected drive leaves the list until it is reconnected | Windows disconnects the device |
| *BitLocker locked* and *Offline* states | Windows only |

## Updates

Updates use [WinSparkle](https://github.com/vslavik/winsparkle) and the `appcast.xml` file of the latest GitHub release. The
app checks once a day, never while a drive is busy, and always asks before installing. Installers are signed with an EdDSA
key, and the app rejects any other. The installer refuses to replace a newer version with an older one.

Installers don't have an Authenticode signature, so Windows shows a warning during installation. The installation guide
([English](install/en.html), [Hebrew](install/he.html)) covers this.

## Stored data

| Location | Content |
| --- | --- |
| `%ProgramData%\DrivePrep\protected-drives.json` | Protected drives |
| `%LocalAppData%\DrivePrep\folder-templates.json` | Folder template |
| `%LocalAppData%\DrivePrep\activity.jsonl` | Activity log |
| `%LocalAppData%\DrivePrep\settings.json` | Last format options |

A file that can't be read is never overwritten, except for the settings, which return to their defaults.
