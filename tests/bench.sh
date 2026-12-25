# The whole PC with and without the installed copy: on, off, off, on. Closes it for about 40 seconds and starts it again.
I="${GLASS_DESKTOP:?Set it to the folder of the installed copy}"; run() { tasklist //FI "IMAGENAME eq GlassDesktop.exe" | grep -q Glass; }; B=bin/BenchTest.exe
$B on; "$I/GlassDesktop.exe" --quit; for i in $(seq 40); do run || break; sleep .3; done; sleep 4; $B off; $B off
n=$(wc -l < "$I/GlassDesktop.exe.log"); explorer.exe "$(cygpath -w "$I/GlassDesktop.exe")"; for i in $(seq 60); do tail -n +$((n+1)) "$I/GlassDesktop.exe.log" | grep -q "file finder ready" && break; sleep .4; done; sleep 5; $B on; run && echo running again
