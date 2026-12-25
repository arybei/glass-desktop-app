# Waits for an idle PC before each part; installs the new build in between.
P="powershell -NoProfile -ExecutionPolicy Bypass -File"; I="${GLASS_DESKTOP:?Set it to the folder of the installed copy}"
V(){ timeout 20 ./bin/QuickPanelTest.exe real 2>/dev/null | grep -m1 -o "level=[0-9]* muted=[A-Za-z]*"; }
W(){ $P tests/away.ps1 ${1:-300} >/dev/null || { echo "PC in use, stopped before: $2"; exit 0; }; }
W 1500 tests; echo "== quick panel"; timeout 50 ./bin/QuickPanelTest.exe ui | grep -E "FAIL|passed"
W 300 spotify; echo "== spotify"; timeout 30 ./bin/RemoteTest.exe front
W 300 start; echo "== start"; timeout 50 ./bin/StartTest.exe | grep -E "FAIL|passed"
W 300 shortcuts; a=$(V); echo "== shortcuts, volume $a"; m=""; echo "$a" | grep -q "muted=False" && m=volume; $P tests/keys.ps1 $m; echo "volume now $(V)"
W 300 idle; echo "== idle"; $P tests/idle.ps1; tail -3 "$I/GlassDesktop.exe.log"
