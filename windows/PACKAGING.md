# Building and servicing Windows packages

Run the build from PowerShell with a fresh Windows x64 Python 3.13 virtual environment containing the project with its dev and voice extras. The builder reads the dependency tree from installed wheel metadata and checks each pin against the source checkout. It excludes the Pythonwin IDE and non-x64 audio binaries.

The default build is unsigned. For a signed release, install Windows SDK SignTool and make it available on PATH. Supply a code-signing certificate thumbprint from the current user certificate store and the certificate authority’s HTTPS RFC 3161 timestamp URL.

~~~powershell
& '.\windows\build.ps1' -SigningThumbprint $thumbprint -TimestampUrl $timestampUrl
~~~

The script signs and verifies the desktop executable before hashing its contents, the uninstaller before packaging, and setup after embedding the ZIP. A signing or verification error stops the build. No private key file or password belongs in the checkout.

## Setup and removal

1. Double-click **ParachutingSetup.exe** and choose **Install**. Setup includes Python and adds a Start menu shortcut for your Windows account.
2. Keep the window open while the progress bar is moving. When setup finishes, choose **Open Parachuting** to get started or **Finish** to open it later from Start.
3. [Connect your preferred AI provider](../README.md#connect-a-model) and try a request in Preview.

For an upgrade, close the app and any MCP client using its runtime. Run the new installer and choose **Update**. Setup saves your previous installation in a separate folder and displays its location. Inspect the backup for personal files before removing it.

Use **Settings → Apps → Installed apps → Parachuting** to remove the installed version. The uninstaller runs a temporary copy so the installed executable can be removed. It leaves changed files, additional files, backups and user settings in place. A small helper executable can remain in the Windows temporary folder.

For a portable installation, extract the ZIP or run setup with **/extract** followed by a new folder path. This does not register an application or create a shortcut. Remove a portable copy manually.

## Package checks

Run the extracted **Uninstall.exe** with **/verify** to compare the packaged files against its embedded SHA-256 inventory without touching the registry or removing files. Exit code 0 indicates a match. The inventory excludes the uninstaller itself, so also check the release artifact digest and, where applicable, the signature.

On pushes to main, Windows CI builds both the pinned Preview 12 source and this checkout on a fresh GitHub-hosted runner. The installation check drives the real Install, Update and Finish dialogs, launches the Start menu shortcut, checks the registered location, upgrade version and package inventory, then follows the registered uninstall command to its verified temporary helper. It verifies the previous installation and a checksum document outside the package inventory survive. This check is restricted to disposable hosted runners and does not run for pull requests.
