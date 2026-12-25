I="${GLASS_DESKTOP:?Set it to the folder of the installed copy}"
"$I/GlassDesktop.exe" --quit; for i in $(seq 20); do powershell -NoProfile -Command "if(Get-Process GlassDesktop -ea 0){exit 1}" && break; sleep .5; done
powershell -NoProfile -ExecutionPolicy Bypass -File tests/state.ps1 | grep -E "screen|TrayWnd"
cp bin/Release.exe "$I/GlassDesktop.exe" && cp bin/Release.exe.config "$I/GlassDesktop.exe.config"; cmp bin/Release.exe "$I/GlassDesktop.exe" && echo same
explorer.exe "$(cygpath -w "$I/GlassDesktop.exe")"; sleep 16; tail -3 "$I/GlassDesktop.exe.log"
powershell -NoProfile -ExecutionPolicy Bypass -File tests/state.ps1 | grep -E "screen|Top bar|TrayWnd"
