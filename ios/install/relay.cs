// Joins its input and output to Apple's USB service on this PC (iTunes, port 27015), so that xtool in WSL can reach an iPhone on a cable without changes to the network or firewall.
using System; using System.IO; using System.Net.Sockets; using System.Threading;
static class Relay
{
    static void Copy(Stream from, Stream to) { var b = new byte[65536]; try { for (int n; (n = from.Read(b, 0, b.Length)) > 0;) { to.Write(b, 0, n); to.Flush(); } } catch (IOException) { } catch (ObjectDisposedException) { } }
    static int Main()
    {
        TcpClient c; try { c = new TcpClient("127.0.0.1", 27015) { NoDelay = true }; } catch (SocketException) { return 1; }
        var s = c.GetStream(); var up = new Thread(() => { Copy(Console.OpenStandardInput(), s); Environment.Exit(0); }) { IsBackground = true }; up.Start(); Copy(s, Console.OpenStandardOutput()); return 0;
    }
}
