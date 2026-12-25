"""Listens inside WSL only (127.0.0.1:27015) and hands every connection to relay.exe."""
import os, socket, subprocess, threading
HERE = os.path.dirname(os.path.abspath(__file__))

def pump(read, write, end):
    try:
        while data := read(65536):
            write(data)
    except OSError:
        pass
    finally:
        end()

def serve(c):
    p = subprocess.Popen([os.path.join(HERE, "relay.exe")], stdin=subprocess.PIPE, stdout=subprocess.PIPE, bufsize=0)
    def send(d):
        while d:
            d = d[p.stdin.write(d):]
    def stop():
        try: c.shutdown(socket.SHUT_RDWR)
        except OSError: pass
        p.kill()
    threading.Thread(target=pump, args=(c.recv, send, stop), daemon=True).start()
    pump(p.stdout.read, c.sendall, stop)
    p.wait(); c.close()

s = socket.create_server(("127.0.0.1", 27015))
while True:
    threading.Thread(target=serve, args=(s.accept()[0],), daemon=True).start()
