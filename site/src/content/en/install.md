---
title: Install TTRPG.Codex
lead: Download, start, share a link with your players. No cloud account, and nothing else to install.
open: download, first-run
description: How to install TTRPG.Codex on Windows, macOS or Linux, let players join from their own devices, install it on a phone, back up your campaigns and run it from source.
---

TTRPG.Codex runs on **your computer**, the GM's. Your players open it in an ordinary web browser, so there is nothing for them to install. Everything below takes about five minutes.

## Choose a download {#download}

<!-- downloads -->

If you are not sure which to take, take the installer. Each package already contains the .NET runtime it needs.

> [!NOTE]
> The packages are not code-signed yet, so Windows and macOS stop them the first time. The steps below show where to click.

## Windows {#windows}

1. Run `TTRPG.Codex-<version>-win-x64-setup.exe`.
2. If **Windows protected your PC** appears, choose **More info**, then **Run anyway**.
3. Finish the installer and start **TTRPG.Codex** from the Start menu.

Prefer no installer? Unzip the `.zip` anywhere and run `launcher\ttrpg-codex-tray.exe`.

## macOS {#macos}

1. Open the `.pkg`. macOS says it can't check the file and does not open it. Choose **Done**, not **Move to Trash**.
2. Open **System Settings > Privacy & Security** and scroll down to **Security**. Beside the line about the file, choose **Open Anyway**. The button is there for about an hour after you tried to open the file.
3. Confirm with your password or Touch ID, and finish the installer.
4. Start **TTRPG.Codex** from Applications. Its icon appears in the menu bar.

If macOS stops the app itself too, allow it once in the same place. On versions before macOS 15 Sequoia there is a shorter way: right-click the file and choose **Open**.

Prefer no installer? Extract the `.tar.gz` and run `launcher/ttrpg-codex-tray`.

## Linux {#linux}

Install the package, then start **TTRPG.Codex** from your applications menu:

```sh
sudo apt install ./ttrpg-codex_<version>_amd64.deb
```

The app lives in `/opt/ttrpg-codex`, and a `ttrpg-codex` command is added to your PATH. Prefer a plain archive? Extract the `.tar.gz` and run `launcher/ttrpg-codex-tray`.

> [!TIP]
> GNOME does not show tray icons unless an AppIndicator extension is installed. Without one the launcher still works: it keeps a normal window, which minimizes instead of hiding.

## First start {#first-run}

The first start takes a little longer while the database is prepared. Then:

1. A welcome window asks who will be playing. Choose [[ui:Launcher.Welcome.HostTitle]] to let players on your Wi-Fi join, or [[ui:Launcher.Welcome.SoloTitle]] to keep it to this computer for now. You can change this at any time.
2. Your browser opens the app at `http://localhost:5080`.
3. Create an account. **The first account becomes the server administrator.** The app then asks who can sign up and make campaigns. The answers already chosen are safe, and you can [change them later](/guide/server/#sign-up).
4. Press [[ui:Page.Home.New]], name your campaign and pick a game system. [Your first session](/guide/first-session/) takes you from there to the table.

TTRPG.Codex now lives in your system tray (the menu bar on macOS). Its menu starts and stops the server, copies the link for your players and opens the log. Closing the launcher window does **not** stop the game; use [[ui:Launcher.Quit]] for that.

## Let your players join {#players}

The app runs on your computer, so players need a link that reaches it. If they are new to this, send them [Joining a game](/guide/join/) too.

### In the same room, or on the same Wi-Fi {#wifi}

1. In the launcher, turn on [[ui:Launcher.Lan.Toggle]]. Your firewall may ask once: allow **private networks**.
2. Click [[ui:Launcher.QrCode]] and let players scan it with their phone camera, or click [[ui:Launcher.CopyLink]] and send it to them.
3. In your campaign, copy the **invite link** from the Overview page and send that as well. Players create an account and they are in.

Keep the computer awake and plugged in while you play: if it sleeps, everyone is disconnected.

### Players somewhere else {#remote}

Both ways below use [Tailscale](https://tailscale.com), which is free for personal use. Install it on your computer and sign in first.

**One link that works anywhere.** This is the easier way, because your players install nothing.

1. Create your own account in the app first. Once the link is open, a new account needs an invite.
2. In the launcher, turn on [[ui:Launcher.Funnel.Toggle]] and press [[ui:Launcher.Funnel.Confirm]]. The first time, a page opens where you approve it.
3. Copy the **invite link** from your campaign's Overview and send it. It now works from any network.

While this is on, anyone who finds the address can reach your sign-in page, but a new account needs an invite to a campaign. It switches itself off when you press [[ui:Launcher.Quit]] in the launcher, so turn it on again next time.

**A private link.** Only people you share your computer with can reach it.

1. Each player installs Tailscale too, and signs in.
2. In Tailscale, share your computer with each player.
3. In the launcher, turn on [[ui:Launcher.Lan.Toggle]]. A link labelled [[ui:Launcher.Link.Tailscale]] appears. Send it to them. They open it in their browser while Tailscale is on.

> [!WARNING]
> Do not forward a port on your router instead. That puts the app on the internet without the encryption and the invite rule you get from the switch in the launcher.

### If a player cannot connect {#cant-join}

Click [[ui:Launcher.CantJoin]] in the launcher. It checks the server, your network and your address, and tells you what to fix, starting with the first red item. The usual causes:

- The firewall blocked it. Allow TTRPG.Codex on private or home networks.
- Guest or café Wi-Fi often stops devices from seeing each other. Use your normal Wi-Fi, or Tailscale.
- Your computer's address changed after a restart or a new network. Copy the new link from the launcher and send it again.
- Network access was switched on after the server started. Stop the server and start it again.

## Install it on a phone {#phone}

The web app is installable, so a player can keep it on their home screen like any other app.

1. Open the link in Safari (iPhone and iPad) or Chrome (Android).
2. Choose **Add to Home Screen**.

It then opens full-screen with its own icon. The live table needs a connection to your computer; when offline you get a plain "you're offline" page instead of stale data.

## Your data, backups and updates {#data}

Campaigns live in a database in your user folder, never inside the program folder, so **updating or reinstalling never touches them**.

| System | Data folder |
| --- | --- |
| Windows | `%LOCALAPPDATA%\TTRPG.Codex` |
| macOS | `~/Library/Application Support/TTRPG.Codex` |
| Linux | `~/.local/share/ttrpg-codex` |

The launcher menu opens these folders for you: [[ui:Launcher.Tray.Data]], [[ui:Launcher.Tray.ContentFolder]] and [[ui:Launcher.Tray.BackupsFolder]]. Your own game systems and content packs go in the `content` folder inside the data folder.

Once a day, the server writes a backup into the Backups folder by itself, and keeps the last seven. Each one holds every campaign, with its pictures and the players' journals, and the accounts with their AI settings (never an API key). To bring something back, the server admin opens [[ui:Page.About.Title]] and, under *[[ui:Page.About.Restore]]*, picks what to restore: campaigns with their pictures and journals, accounts, vault characters. Nothing on the server is overwritten: only what is missing comes back, and a campaign that is still there comes back as a separate copy. If someone here has the same name as an account in the backup, you are asked whether they are the same person: only then do they get that person's private journals and characters. The [[ui:Page.About.Title]] page says when the last backup was written.

Moving to a new computer? Install TTRPG.Codex there, copy a backup's folder into its Backups folder, and choose *[[ui:Admin.Setup.Restore]]* on the first page. Then everyone signs in as before. AI keys, and game systems and content packs you added, do not come back: enter and install those again.

> [!TIP]
> Before a big change, also press [[ui:Campaign.Settings.Export]] in the campaign's Settings. It downloads the whole campaign (characters, sessions, lore, notes and homebrew) as one file you can keep anywhere.

When a new version is out, the server administrator sees a notice on the [[ui:Page.Home.Title]] page and in the launcher, with what is new and a download link. Nothing is downloaded or installed until you ask for it.

**On Windows and on a Mac**, if you used the installer, press [[ui:Launcher.Update.Now]] in the launcher. It downloads the new version, checks that the file arrived whole, and backs up your campaigns. Then the app closes, updates and opens again. If a table is running, it warns you first. On a Mac you enter your computer's password once. If the download or the backup fails, the launcher says so and nothing changes. If your table was open to the internet, turn that on again afterwards.

**On Linux, or if you unpacked the app from an archive**, finish any running table, press [[ui:Launcher.Quit]] in the launcher, and install or unpack the newer version over the old one. This works on Windows and a Mac too.

The server looks for a new version once a day. It asks GitHub which one is the latest, and sends nothing about you, your players or your campaigns. You can turn this off on the [[ui:Admin.Title]] page. If the server has no internet, it stops trying after three days and tells you once: download the new version on another computer and install it as usual.

To uninstall, use *Apps & features* on Windows, delete the app from Applications on macOS, or run `sudo apt remove ttrpg-codex` on Linux. Your campaigns stay in the data folder until you delete it.

## More game systems {#systems}

The app comes with the SRD game system. Other systems are released beside each version as separate downloads, so you install only the ones you use. The [Game systems](/systems/) page shows what there is.

1. Sign in as the server administrator and press [[ui:Page.Home.New]]. The systems you do not have are listed under the game system. The [[ui:Page.Library.Title]] lists them too, and [[ui:Page.Systems.GetLink]] on the [[ui:Page.About.Title]] page has them all, with updates.
2. Press [[ui:Page.Systems.Install]] beside one. It is downloaded and checked, and then shown with what it will add.
3. Press [[ui:Page.About.InstallConfirm]]. A campaign can use the system from then on.

The list comes with the app, but downloading a system needs an internet connection. With no connection, download the system from the [Game systems](/systems/) page on another computer, and use [[ui:Page.Systems.FileHeading]] on the same page. Installing a system never touches your campaigns. To make a system of your own, see [Make a system](/make-a-system/).

### Update a system, or go back to an older one {#system-updates}

A new version of the app can bring newer copies of the systems you installed. When it does, the [[ui:Page.Home.Title]] page says so. Press [[ui:Page.Updates.Review]], then the update button beside the system. You see what changes before anything is replaced, and a table that is running keeps its rules until it ends.

You can also do it with a file: download the system's zip and choose it under [[ui:Page.Systems.FileHeading]]. If you already have that system, the file replaces it, whether it is newer or older. So to go back, download the zip from the page of an [older release](https://github.com/myarichuk/TTRPG.Codex/releases) and install it the same way. The app warns you that it is an older version, and does not nag you to update it again until there is something newer.

> [!WARNING]
> If you edited the files of an installed system yourself, an update replaces your changes. Keep a copy of them first.

## Run it from source {#source}

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```sh
git clone https://github.com/myarichuk/TTRPG.Codex.git
cd TTRPG.Codex
dotnet run --project src/Codex.Web
```

Open `http://localhost:5183`, create an account and a campaign, and share the invite link. Data lives in an embedded RavenDB in the same per-user folder the installed app uses (on macOS, `~/Library/Application Support/TTRPG.Codex/RavenData`), with the `Keys` folder that protects stored AI keys beside it; change it with the `Codex:DataDirectory` setting. Content is loaded from the folders in `Codex:ContentDirectories` in `appsettings.json`. Run the tests with `dotnet test`.

To let players on your network join a source run, bind to all addresses:

```sh
ASPNETCORE_URLS=http://0.0.0.0:5183 dotnet run --project src/Codex.Web
```

## Troubleshooting {#troubleshooting}

**The browser did not open.** Open `http://localhost:5080` yourself, or use [[ui:Launcher.Tray.Open]] from the tray menu.

**The server would not start.** Another program may be using port 5080, often a second copy of TTRPG.Codex. Close it and start again. The launcher's log ([[ui:Launcher.Tray.Log]]) shows the details; send it to whoever is helping you.

**The first start is slow.** That is normal. Later starts are quick.

**Something looks wrong after an update.** Hard-refresh the page (Ctrl+F5, or Cmd+Shift+R on a Mac).

**Printing a book says there is no browser.** The book is printed by Chrome, Edge or Chromium on the machine that runs the server. Install one, or set `CODEX_BOOK_BROWSER` to the path of its program, and press [[ui:Campaign.Book.Draft.Download]] again.

**Someone forgot their password.** In the launcher, press [[ui:Launcher.Reset]] and choose who. See [Forgotten passwords](/guide/server/#passwords).

Still stuck? [Open an issue](https://github.com/myarichuk/TTRPG.Codex/issues) and attach the log.
