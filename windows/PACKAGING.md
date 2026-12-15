# Building and servicing Windows packages

Run the build from PowerShell with a fresh Windows x64 Python 3.13 virtual environment containing the project with its dev and voice extras. The builder reads the dependency tree from installed wheel metadata and checks each pin against the source checkout. It excludes the Pythonwin IDE and non-x64 audio binaries.

The default build is unsigned. For a signed release, install Windows SDK SignTool and make it available on PATH. Supply a code-signing certificate thumbprint from the current user certificate store and the certificate authority’s HTTPS RFC 3161 timestamp URL.

~~~powershell
& '.\windows\build.ps1' -SigningThumbprint $thumbprint -TimestampUrl $timestampUrl
~~~

The script signs and verifies the desktop executable before hashing its contents, the uninstaller before packaging, and setup after embedding the ZIP. A signing or verification error stops the build. No private key file or password belongs in the checkout.

## Setup and removal

Close the app and any MCP client using its runtime before upgrading or uninstalling. Running setup normally prompts before changing the current account. An upgrade moves the previous installation to a sibling backup folder and displays its path. Inspect it for personal files before removing it. The old folder stays separate from the new installation.

Use **Settings → Apps → Installed apps → Parachuting** to remove the installed version. The uninstaller runs a temporary copy so the installed executable can be removed. It leaves changed files, additional files, backups and user settings in place. A small helper executable can remain in the Windows temporary folder.

For a portable installation, extract the ZIP or run setup with **/extract** followed by a new folder path. This does not register an application or create a shortcut. Remove a portable copy manually.

## Package checks

Run the extracted **Uninstall.exe** with **/verify** to compare the packaged files against its embedded SHA-256 inventory without touching the registry or removing files. Exit code 0 indicates a match. The inventory excludes the uninstaller itself, so also check the release artifact digest and, where applicable, the signature.
