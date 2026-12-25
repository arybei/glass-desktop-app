# The copy for others, in an empty folder, on this PC. Assumes no other copy runs. Prints what is on screen, no titles of other apps.
D="$(cygpath -u "$TEMP")/gd-friend-$$"; mkdir -p "$D"; cp "bin/share/Glass Desktop/"* "$D/"
"$D/GlassDesktop.exe" & sleep 9
look() { powershell -NoProfile -ExecutionPolicy Bypass -File tests/friend.ps1; }
look; "$D/GlassDesktop.exe"; sleep 1; echo "opened again:"; look
"$D/GlassDesktop.exe" --quit; sleep 3; cat "$D/GlassDesktop.exe.log"; powershell -NoProfile -Command "'left running: '+@(Get-Process GlassDesktop,GlassFiles -ea 0).Count"
