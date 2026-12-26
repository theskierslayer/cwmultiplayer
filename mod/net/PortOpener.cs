using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace CWMultiplayer.Net
{
    /// <summary>
    /// Asks the home router to open one port (UPnP) and closes it again afterwards. Works on its own
    /// thread, because routers can take seconds to answer. Router answers are untrusted: they are size
    /// limited, and only the device that answered, on the local network, is ever contacted.
    /// </summary>
    public sealed class PortOpener
    {
        public enum Result
        {
            Working,
            Open,         // Friends can connect to PublicAddress.
            NoRouter,     // No answer, usually because UPnP is off.
            Refused,      // The router said no.
            NotReachable, // Opened, but the internet provider shares one address between customers.
        }

        private const int TimeoutMs = 3000;
        private const int MaxAnswer = 256 * 1024;
        private const int LeaseSeconds = 4 * 60 * 60; // Closes by itself if the game crashes.
        private const int OnlyPermanentLeases = 725;

        private static readonly Regex ServiceType = new Regex(
            @"<serviceType>\s*(urn:schemas-upnp-org:service:WAN(?:IP|PPP)Connection:[12])\s*</serviceType>",
            RegexOptions.IgnoreCase);
        private static readonly Regex ControlUrl = new Regex(
            @"<controlURL>\s*([^<\s]+)\s*</controlURL>", RegexOptions.IgnoreCase);
        private static readonly Regex Location = new Regex(
            @"^LOCATION:\s*(http://\S+)\s*$", RegexOptions.IgnoreCase | RegexOptions.Multiline);
        private static readonly Regex ExternalAddress = new Regex(
            @"<NewExternalIPAddress>\s*([0-9.]{7,15})\s*</NewExternalIPAddress>", RegexOptions.IgnoreCase);
        private static readonly Regex ErrorCode = new Regex(@"<errorCode>\s*(\d{1,5})\s*</errorCode>",
            RegexOptions.IgnoreCase);

        private static readonly Regex StatusLine = new Regex(@"^HTTP/1\.[01] (\d{3})");
        private static readonly Regex Chunked = new Regex(@"^Transfer-Encoding:\s*chunked\s*$",
            RegexOptions.IgnoreCase | RegexOptions.Multiline);

        private readonly int port;
        private readonly IPEndPoint discovery;
        private readonly Thread worker;
        private readonly object gate = new object();
        private Thread closing;
        private Uri control;
        private string service;
        private volatile bool stopped;
        private volatile Result state = Result.Working;

        public Result State { get { return state; } }

        /// <summary>Set before State becomes Open.</summary>
        public IPAddress PublicAddress { get; private set; }

        public PortOpener(int port) : this(port, new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900)) { }

        /// <param name="discovery">Where to look for a router. Tests point this at a pretend one.</param>
        public PortOpener(int port, IPEndPoint discovery)
        {
            this.port = port;
            this.discovery = discovery;
            worker = new Thread(Run);
            worker.IsBackground = true;
            worker.Start();
        }

        /// <summary>Closes the port again. Returns at once; Wait gives it time when the game quits.</summary>
        public void Stop()
        {
            Thread closer = new Thread(Remove);
            closer.IsBackground = true;
            closer.Start();
            closing = closer;
        }

        public void Wait(int milliseconds)
        {
            if (closing != null)
            {
                closing.Join(milliseconds);
            }
        }

        /// <summary>This PC's address on its own network. Connecting a UDP socket sends nothing.</summary>
        public static IPAddress LocalAddress(IPAddress towards)
        {
            using (Socket probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
            {
                try
                {
                    probe.Connect(new IPEndPoint(towards, 9));
                    return ((IPEndPoint)probe.LocalEndPoint).Address;
                }
                catch (SocketException)
                {
                    return IPAddress.Loopback;
                }
            }
        }

        /// <summary>False for home-network addresses and those an internet provider shares out.</summary>
        public static bool IsPublic(IPAddress address)
        {
            byte[] b = address.GetAddressBytes();
            return b.Length == 4 && !IsHome(address) && b[0] != 0 && b[0] < 224
                && !(b[0] == 100 && b[1] >= 64 && b[1] < 128)
                && !(b[0] == 192 && b[1] == 0 && b[2] == 0);
        }

        private static bool IsHome(IPAddress address)
        {
            byte[] b = address.GetAddressBytes();
            return b.Length == 4 && (b[0] == 10 || b[0] == 127 || b[0] == 172 && b[1] >= 16 && b[1] < 32
                || b[0] == 192 && b[1] == 168 || b[0] == 169 && b[1] == 254);
        }

        private void Run()
        {
            Result result;
            try
            {
                lock (gate)
                {
                    result = Open();
                }
            }
            catch (Exception)
            {
                // Hosting still works through Steam, so any router trouble only means "not opened".
                result = Result.NoRouter;
            }
            state = result;
        }

        private Result Open()
        {
            bool refused = false;
            foreach (Uri description in Discover())
            {
                if (stopped)
                {
                    break;
                }
                try
                {
                    if (!FindService(description))
                    {
                        continue;
                    }
                    int error = Add(LeaseSeconds);
                    if (error == OnlyPermanentLeases)
                    {
                        error = Add(0);
                    }
                    if (error != 0)
                    {
                        refused = true;
                        control = null;
                        continue;
                    }
                    int ignored;
                    Match match = ExternalAddress.Match(Call("GetExternalIPAddress", string.Empty, out ignored));
                    IPAddress address;
                    if (!match.Success || !IPAddress.TryParse(match.Groups[1].Value, out address) || !IsPublic(address))
                    {
                        return Result.NotReachable;
                    }
                    PublicAddress = address;
                    return Result.Open;
                }
                catch (SocketException)
                {
                    // This device stopped answering. Another one may still work.
                }
            }
            return refused ? Result.Refused : Result.NoRouter;
        }

        private List<Uri> Discover()
        {
            List<Uri> found = new List<Uri>();
            using (Socket socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
            {
                foreach (string target in new[]
                {
                    "urn:schemas-upnp-org:device:InternetGatewayDevice:1",
                    "urn:schemas-upnp-org:device:InternetGatewayDevice:2",
                })
                {
                    byte[] question = Encoding.ASCII.GetBytes("M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\n"
                        + "MAN: \"ssdp:discover\"\r\nMX: 2\r\nST: " + target + "\r\n\r\n");
                    socket.SendTo(question, discovery);
                }
                DateTime end = DateTime.UtcNow.AddMilliseconds(TimeoutMs);
                byte[] buffer = new byte[2048];
                while (found.Count < 4 && !stopped)
                {
                    int left = (int)(end - DateTime.UtcNow).TotalMilliseconds;
                    if (left <= 0 || !socket.Poll(left * 1000, SelectMode.SelectRead))
                    {
                        break;
                    }
                    EndPoint sender = new IPEndPoint(IPAddress.Any, 0);
                    int size;
                    try
                    {
                        size = socket.ReceiveFrom(buffer, ref sender);
                    }
                    catch (SocketException)
                    {
                        continue; // For example an answer larger than the buffer.
                    }
                    Match match = Location.Match(Encoding.ASCII.GetString(buffer, 0, size));
                    IPAddress from = ((IPEndPoint)sender).Address;
                    Uri uri;
                    if (match.Success && Uri.TryCreate(match.Groups[1].Value, UriKind.Absolute, out uri)
                        && uri.Host == from.ToString() && IsHome(from) && !found.Contains(uri))
                    {
                        found.Add(uri);
                        end = DateTime.UtcNow.AddMilliseconds(Math.Min(left, 500));
                    }
                }
            }
            return found;
        }

        private bool FindService(Uri description)
        {
            int status;
            string text = Ask("GET", description, string.Empty, string.Empty, out status);
            foreach (string entry in Services(text))
            {
                Match type = ServiceType.Match(entry);
                Match path = ControlUrl.Match(entry);
                Uri uri;
                if (type.Success && path.Success && Uri.TryCreate(description, path.Groups[1].Value, out uri)
                    && uri.Scheme == "http" && uri.Host == description.Host)
                {
                    service = type.Groups[1].Value;
                    control = uri;
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// The parts between service tags. Goes through the text once: a pattern that looks for the closing tag
        /// from every opening tag takes minutes on an answer that is made to be slow.
        /// </summary>
        private static IEnumerable<string> Services(string text)
        {
            const string open = "<service>", close = "</service>";
            int start = text.IndexOf(open, StringComparison.OrdinalIgnoreCase);
            while (start >= 0)
            {
                int end = text.IndexOf(close, start, StringComparison.OrdinalIgnoreCase);
                if (end < 0)
                {
                    yield break;
                }
                yield return text.Substring(start, end - start);
                start = text.IndexOf(open, end, StringComparison.OrdinalIgnoreCase);
            }
        }

        private int Add(int lease)
        {
            int error;
            Call("AddPortMapping", Mapping()
                + "<NewInternalPort>" + port + "</NewInternalPort>"
                + "<NewInternalClient>" + LocalAddress(IPAddress.Parse(control.Host)) + "</NewInternalClient>"
                + "<NewEnabled>1</NewEnabled>"
                + "<NewPortMappingDescription>Cold Waters multiplayer</NewPortMappingDescription>"
                + "<NewLeaseDuration>" + lease + "</NewLeaseDuration>", out error);
            return error;
        }

        private string Mapping()
        {
            return "<NewRemoteHost></NewRemoteHost><NewExternalPort>" + port + "</NewExternalPort>"
                + "<NewProtocol>TCP</NewProtocol>";
        }

        private void Remove()
        {
            stopped = true;
            lock (gate)
            {
                if (control == null)
                {
                    return;
                }
                try
                {
                    int ignored;
                    Call("DeletePortMapping", Mapping(), out ignored);
                }
                catch (Exception)
                {
                    // Nothing on this thread may crash the game. The router forgets the port when the lease ends.
                }
                control = null;
            }
        }

        /// <summary>error is 0 on success, the router's error code when it refuses, or -1 without a code.</summary>
        private string Call(string action, string arguments, out int error)
        {
            string body = "<?xml version=\"1.0\"?>\r\n"
                + "<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\" "
                + "s:encodingStyle=\"http://schemas.xmlsoap.org/soap/encoding/\"><s:Body>"
                + "<u:" + action + " xmlns:u=\"" + service + "\">" + arguments + "</u:" + action + ">"
                + "</s:Body></s:Envelope>\r\n";
            string headers = "Content-Type: text/xml; charset=\"utf-8\"\r\n"
                + "SOAPAction: \"" + service + "#" + action + "\"\r\n"
                + "Content-Length: " + body.Length + "\r\n";
            int status;
            string answer = Ask("POST", control, headers, body, out status);
            Match match = ErrorCode.Match(answer);
            error = status == 200 ? 0 : match.Success ? int.Parse(match.Groups[1].Value) : -1;
            return answer;
        }

        /// <summary>
        /// One web request over a plain socket. The game ships without Mono.Security.dll, which .NET's own
        /// web classes need even for unencrypted requests.
        /// </summary>
        private static string Ask(string method, Uri address, string headers, string body, out int status)
        {
            using (Socket socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
            {
                IAsyncResult connecting = socket.BeginConnect(IPAddress.Parse(address.Host), address.Port, null, null);
                if (!connecting.AsyncWaitHandle.WaitOne(TimeoutMs, false))
                {
                    throw new SocketException((int)SocketError.TimedOut);
                }
                socket.EndConnect(connecting);
                socket.SendTimeout = TimeoutMs;
                byte[] question = Encoding.ASCII.GetBytes(method + " " + address.PathAndQuery + " HTTP/1.1\r\n"
                    + "Host: " + address.Host + ":" + address.Port + "\r\nConnection: close\r\n" + headers + "\r\n" + body);
                for (int sent = 0; sent < question.Length;)
                {
                    sent += socket.Send(question, sent, question.Length - sent, SocketFlags.None);
                }
                return ReadAnswer(socket, out status);
            }
        }

        private static string ReadAnswer(Socket socket, out int status)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(TimeoutMs);
            byte[] buffer = new byte[MaxAnswer];
            int count = 0;
            // Reads until the router hangs up. One that forgets to only costs us the time limit.
            while (count < buffer.Length)
            {
                int left = (int)(end - DateTime.UtcNow).TotalMilliseconds;
                if (left <= 0 || !socket.Poll(left * 1000, SelectMode.SelectRead))
                {
                    break;
                }
                int read = socket.Receive(buffer, count, buffer.Length - count, SocketFlags.None);
                if (read == 0)
                {
                    break;
                }
                count += read;
            }
            string text = Encoding.ASCII.GetString(buffer, 0, count);
            Match first = StatusLine.Match(text);
            int content = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            if (!first.Success || content < 0)
            {
                throw new SocketException((int)SocketError.ConnectionReset);
            }
            status = int.Parse(first.Groups[1].Value);
            string body = text.Substring(content + 4);
            return Chunked.IsMatch(text.Substring(0, content + 2)) ? JoinChunks(body) : body;
        }

        /// <summary>Undoes the piecewise form that some routers answer in: a size line before each piece.</summary>
        private static string JoinChunks(string body)
        {
            StringBuilder whole = new StringBuilder();
            int at = 0;
            while (true)
            {
                int line = body.IndexOf("\r\n", at, StringComparison.Ordinal);
                int size;
                if (line < 0 || !int.TryParse(body.Substring(at, line - at).Split(';')[0].Trim(),
                    System.Globalization.NumberStyles.AllowHexSpecifier,
                    System.Globalization.CultureInfo.InvariantCulture, out size)
                    || size <= 0 || size > body.Length - line - 2)
                {
                    return whole.ToString();
                }
                whole.Append(body, line + 2, size);
                at = Math.Min(body.Length, line + 2 + size + 2);
            }
        }
    }
}
