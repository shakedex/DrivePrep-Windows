![DrivePrep. Format, name and speed-test drives before you offload](docs/images/banner.png)

DrivePrep gets external drives ready for camera footage. Format, name and speed-test a stack of drives in one go, instead of one by one in Disk Management.

- Format several drives at once and number them: PROD_01, PROD_02, PROD_03
- Turn off indexing and create your folders on every drive
- Spot a bad cable or a slow drive before the shoot
- Lock the drives nobody should touch

**[Download DrivePrep](https://github.com/shakedex/DrivePrep-Windows/releases/latest)**: free, for Windows 11 on Intel and AMD. It sends nothing about you or your drives. Also available [for Mac](https://github.com/shakedex/DrivePrep).

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/window-dark.png">
  <img alt="The DrivePrep window: eight drives in a table with used space, format, connection, indexing, write speed, read speed and status" src="docs/images/window-light.png">
</picture>

## Install

If Windows shows a warning when you open the installer, click **More info**, then **Run anyway**.

<p>
  <img alt="The Windows warning with More info circled" src="docs/install/pictures/05-more-info.en.webp" width="360">
  <img alt="The Windows warning with Run anyway circled" src="docs/install/pictures/06-run-anyway.en.webp" width="360">
</p>

If Smart App Control is turned on, Windows blocks the installer and doesn't offer **Run anyway**.

## Format drives

1. Select the drives and click **Format**.
2. Name the first one and click **Number** to name the rest.
3. Choose the format, and whether you want indexing off and folders.
4. Check what will be erased, shown in red, and click **Erase**. Windows asks for permission once.
5. When a drive says **Ready**, it's good to go.

> [!WARNING]
> Erasing can't be undone. Unplug card readers first: a camera card can show up in the list like any other drive.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/format-dark.png">
  <img alt="The Format window: two drives, the data on each, their new names, and the Erase 2 Drives button" src="docs/images/format-light.png">
</picture>

**Which format?** exFAT works on Windows and Mac. NTFS is for Windows. A Mac can read it, but can't write to it without extra software.

**Drives from a Mac** say **Unread**: Windows can't see what is on them. That doesn't mean they are empty.

## Protect a drive

Select a drive and click **Protect**. DrivePrep won't erase, rename or write to it, even after you rename it or plug it in somewhere else. Click the lock to undo it.

Other apps, like Disk Management, can still erase it.

## Test the speed

**Check the cable first.** If **Connection** is orange, the drive is running at USB 2 speed. Copying 1 TB would take hours instead of minutes.

**Then test the drive.** Many SSDs start fast and slow down when their cache fills up. A 5 GB test can miss that, so use 100 GB before a big offload.

## Eject

To use an ejected drive again, unplug it and plug it back in. Two drives in one enclosure are ejected together, so select both.

## If something goes wrong

| It says | What to do |
| --- | --- |
| **Couldn't erase** | The reason is right under it. Fix that and format again |
| **Not finished** | The drive was erased, but not everything was set up. Format it again |
| *Still in use* | Close any file or window that is open on the drive, then try again |
| **Not mounted** | Click **Mount** |
| **Unread** | Windows can't read the drive. It can still be formatted, which erases it |
| **BitLocker locked** | Unlock it in File Explorer to see what is on it |
| **… test file** | A speed test was cut off. Click **Remove Test File** |
| **Can't read the protected list** | Every drive is locked to be safe. Click **Show in Explorer** to see the file |

**… > Activity** shows everything you did to each drive, with speeds and errors.

Found a bug? Choose **… > Copy Details** and paste it into a [new issue](https://github.com/shakedex/DrivePrep-Windows/issues/new).

---

[Build it yourself](DEVELOPMENT.md) · [MIT licence](LICENSE) · [Third-party notices](installer/Notices.txt)
