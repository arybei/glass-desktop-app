P="powershell -NoProfile -ExecutionPolicy Bypass -File"; $P build.ps1 -Out GlassTest -Sources src/Core,tests/GlassTest.cs -Target exe | grep -E "error|built" 
rm -f bin/GlassTest.exe.log; for m in light dark; do ./bin/GlassTest.exe $m $@ & sleep 1.8; $P tests/shot.ps1 -X 805 -Y 720 -W 950 -H 150 -Out bin/glass-$m.png; wait; done; cat bin/GlassTest.exe.log 2>/dev/null
