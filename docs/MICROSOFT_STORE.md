# Microsoft Store

The release can also make a Microsoft Store package (`.msix`) of the Windows app and submit it. Both are optional: the GitHub release goes
out whether or not any of this is set up, and whether or not it succeeds.

## What the Store copy does differently

- **Data folder.** Windows redirects a folder that a Store app makes under `%LOCALAPPDATA%` into the app's own package, and deletes it, campaigns
  and backups included, when the app is uninstalled. So a Store copy makes `%USERPROFILE%\TTRPG.Codex Data` instead. If `%LOCALAPPDATA%\TTRPG.Codex`
  is already there, from the ordinary installer, it uses that one, which survives. An ordinary copy opens the Store copy's folder when it is the only
  one. When both are there, each keeps to its own (`LauncherPaths.WindowsDataHome`).
- **Updates.** The Store updates the app. The launcher sets `Codex:StoreCopy`, so the server does not look for newer releases and says who updates it.
  Game systems are still updated in the app.
- **Firewall.** The package brings a rule that lets the players' devices reach the server. It covers private and public networks, because Windows often
  calls home Wi-Fi public. The server listens to the network only after the GM turns that on.

`packaging/windows/store-package.ps1` makes the package from a built app folder, and `packaging/windows/store-smoke-test.ps1` installs, starts and
uninstalls it on a clean machine. The capability `unvirtualizedResources` would also solve the folder, but developers report that the Store refuses it.

## Setting it up, once

Only the owner of the repository can do this.

1. **Open a developer account** at <https://storedeveloper.microsoft.com> (individual, free; it asks for an ID and a selfie).
2. **Reserve the name** TTRPG.Codex in [Partner Center](https://partner.microsoft.com/dashboard): Apps and games > New product > MSIX or PWA app.
3. **Copy the identity.** On the app's *Product identity* page are the values for these repository **variables** (Settings > Secrets and variables >
   Actions > Variables). They are public, not secret.

   | Variable | In Partner Center |
   | --- | --- |
   | `STORE_IDENTITY_NAME` | Package/Identity/Name |
   | `STORE_PUBLISHER` | Package/Identity/Publisher (`CN=...`) |
   | `STORE_PUBLISHER_NAME` | Package/Properties/PublisherDisplayName |
   | `STORE_PRODUCT_ID` | Store ID |

   From then on every finished release also makes the package, in the run's artifact `store-package`.
4. **Make a release**, which publishes the privacy page of the website too. Download `store-package` from the run.
5. **Make the first submission by hand** with that file: Microsoft's tool can only update an app that is already in the Store. See the next section.
6. **Give GitHub access**, for the updates. In Partner Center, under Account settings > User management, link or create a Microsoft Entra tenant, add an
   Entra application with the **Manager** role, and make a key for it. Put these in the repository's **secrets**:

   | Secret | Value |
   | --- | --- |
   | `AZURE_AD_TENANT_ID` | Tenant ID |
   | `AZURE_AD_APPLICATION_CLIENT_ID` | Client ID |
   | `AZURE_AD_APPLICATION_SECRET` | The key; it expires, so note when |
   | `SELLER_ID` | Account settings > Legal info > Seller ID |

After that, tick **store** when running the Release workflow. The Store checks each submission, which can take days, so it follows the GitHub release
later. It takes no drafts, pre-releases or versions below 1.0.0. A new submission replaces one that is still open.

## The first submission

- **Privacy policy:** <https://myarichuk.github.io/TTRPG.Codex/privacy/>. **Support:** <https://github.com/myarichuk/TTRPG.Codex/issues>.
- **Category:** not a game (Entertainment or Productivity). It is a companion for games, and games have their own rules.
- **AI:** say in the description that the app can create text and pictures with an AI service the user connects, and that harmful output can be reported
  from the About and AI settings pages.
- **Age rating:** answer that people can share text and pictures with the others at their table, and that AI can create content.
- **`runFullTrust`:** the package is an ordinary desktop app that starts its own local web server and database.
- **Notes for the testers:** "The app starts a server on this computer and opens it in the browser at http://localhost:5080. The first page makes the
  administrator's account; no other sign-in or internet connection is needed. AI features stay off until a key is added."

Not tried yet: a real certification, a second device joining a Store copy, and Windows in S mode.
