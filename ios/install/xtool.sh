#!/bin/bash
# xtool with the relay running beside it.
export USBMUXD_SOCKET_ADDRESS=127.0.0.1:27015
python3 /opt/xtool/relay.py 2>/dev/null & relay=$!; trap 'kill $relay 2>/dev/null' EXIT; sleep .4
/opt/xtool/squashfs-root/AppRun "$@"
