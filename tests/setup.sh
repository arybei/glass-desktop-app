# Installs, updates, fails and removes in a folder of its own. Never touches a copy that runs (/alone).
S="$PWD/bin/release/GlassDesktop-Setup.exe"; D="$(cygpath -u "$TEMP")/gd setup $$"; W="$(cygpath -w "$D")"; K='HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\GlassDesktop'
export MSYS2_ARG_CONV_EXCL='*'; ok() { if [ "$1" = "$2" ]; then echo "ok    $3"; else echo "WRONG $3: $1, not $2"; fi; }; loc() { reg query "$K" /v InstallLocation 2>/dev/null | grep -c "gd setup"; }
[ "$(reg query "$K" 2>/dev/null | wc -l)" = 0 ] || { echo "a copy is installed here already, not testing"; exit 1; }
before=$(tasklist /FI "IMAGENAME eq GlassDesktop.exe" /NH | grep -o "GlassDesktop.exe *[0-9]*" | sort | tr '\n' ' ')
O="$(cygpath -u "$APPDATA")/Microsoft/Windows/Start Menu/Programs/Glass Desktop.lnk"; [ -e "$O" ] && { echo "a shortcut with the old name is here, not testing"; exit 1; }; echo x > "$O"
"$S" /quiet /alone "/dir=$W"; ok $? 0 "installs"; ok "$(ls "$O" 2>/dev/null | wc -l)" 0 "shortcut with the old name gone"; ok "$(ls "$D" | tr '\n' ' ')" "GlassDesktop.exe GlassDesktop.exe.config GlassFiles.exe " "three files, nothing left over"
cmp -s "$D/GlassDesktop.exe" bin/payload/GlassDesktop.exe; ok $? 0 "the program is complete"; ok "$(loc)" 1 "in the list of installed apps"; L="$(cygpath -u "$APPDATA")/Microsoft/Windows/Start Menu/Programs/Gloop.lnk"; ok "$(ls "$L" 2>/dev/null | wc -l)" 1 "in the Start menu"
echo '{"DockSize":77}' > "$D/settings.json"; echo old > "$D/GlassFiles.exe"; "$S" /update /quiet /alone "/dir=$W"; ok $? 0 "updates"; cmp -s "$D/GlassFiles.exe" bin/payload/GlassFiles.exe; ok $? 0 "old file replaced"; ok "$(cat "$D/settings.json")" '{"DockSize":77}' "settings stay"
echo mine > "$D/GlassDesktop.exe"; echo held > "$D/GlassFiles.exe"; powershell -NoProfile -Command "\$f=[IO.File]::Open('$W\\GlassFiles.exe','Open','Read','None'); Start-Sleep 9; \$f.Close()" & sleep 2
"$S" /update /quiet /alone "/dir=$W" 2>/dev/null; ok $? 1 "a blocked file stops the update"; wait; ok "$(cat "$D/GlassDesktop.exe" | head -c 4)$(cat "$D/GlassFiles.exe")" "mineheld" "everything back as it was"; ok "$(ls "$D" | grep -cE 'new|old')" 0 "no leftovers"
"$S" /update /quiet /alone "/dir=$W"; "$D/GlassDesktop.exe" --uninstall --quiet --alone; ok $? 0 "removes"; sleep 4; ok "$(ls "$D" | tr '\n' ' ')" "settings.json " "only the settings are left"; ok "$(loc)$(ls "$L" 2>/dev/null | wc -l)" 00 "gone from Windows' lists"
"$S" /quiet /alone "/dir=$W"; "$D/GlassDesktop.exe" --uninstall --quiet --data --alone; sleep 4; ok "$(ls -d "$D" 2>/dev/null | wc -l)" 0 "folder gone when the settings go too"
ok "$(tasklist /FI "IMAGENAME eq GlassDesktop.exe" /NH | grep -o "GlassDesktop.exe *[0-9]*" | sort | tr '\n' ' ')" "$before" "the running copy was left alone"
