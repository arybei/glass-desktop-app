#!/bin/bash
# Signs the app with the user's own Apple ID and puts it on the iPhone. Run by "Install on iPhone.cmd", in the folder with GlassDesktop.ipa.
[ -f GlassDesktop.ipa ] || { echo "GlassDesktop.ipa is missing next to this file."; exit 1; }
state=$(xtool auth status 2>&1)
if ! grep -qi "logged in" <<< "$state" || grep -qi "not logged in\|logged out" <<< "$state"; then
  echo "Sign in with your Apple ID. For a free one choose 1 (Password)."; echo; xtool auth login || exit 1
fi
echo; echo "Connect the iPhone with a cable, unlock it and tap Trust. Waiting for it..."
xtool devices --wait || exit 1
xtool install GlassDesktop.ipa || { echo; echo "That did not work. Copy the lines above and look them up or ask for help with them (never share your password)."; exit 1; }
echo; echo "Done. On the iPhone: Settings, Privacy & Security, Developer Mode: on. Then Settings, General, VPN & Device Management: trust your Apple ID."
