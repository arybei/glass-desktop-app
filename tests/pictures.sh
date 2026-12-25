# Draws the pictures of the README into docs/pictures: tests/pictures.sh [name ...]. Runs in empty folders of its own, four at a time.
ALL=$(ls -d src/*/ | sed 's#/$##' | paste -sd,); powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1 -Out Pictures -Target exe -Sources "$ALL,tests/Pictures.cs" | grep error && exit 1
mkdir -p docs/pictures; to=$(cygpath -w "$PWD/docs/pictures"); one() { d=$(mktemp -d); cp bin/Pictures.exe bin/Pictures.exe.config "$d/"; "$d/Pictures.exe" "$to" "$@" | grep -vE "^drawn|^0 failed"; cat "$d"/*.log 2>/dev/null | sed "s/^/log ($1): /"; }
names=${*:-$(grep -oE "static void T_\w+" tests/Pictures.cs | sed 's/.*T_//')}
for n in $names; do one $n & [ $(jobs -rp | wc -l) -ge 4 ] && wait -n; done; wait
