using System;
using System.Net;
using System.Net.Sockets;

namespace CWMultiplayer.Net
{
    /// <summary>Carries whole messages, in order, to one other player. Never blocks the game.</summary>
    public interface ILink
    {
        /// <summary>False once the connection has ended and every received message has been read.</summary>
        bool Alive { get; }

        void Send(byte[] message);

        bool TryReceive(out byte[] message);

        void Close();
    }

    /// <summary>
    /// A direct connection. Each message has a 2-byte size in front, which is checked before the message
    /// is read. Memory use is fixed: one incoming message and MaxUnsent outgoing bytes.
    /// </summary>
    public sealed class TcpLink : ILink
    {
        public const int MaxUnsent = 64 * 1024;

        private readonly Socket socket;
        private readonly byte[] incoming = new byte[2 + Wire.MaxMessage];
        private readonly byte[] outgoing = new byte[MaxUnsent];
        private readonly IAsyncResult connecting;
        private int incomingCount;
        private int outgoingCount;
        private bool connected;

        public bool Alive { get; private set; }

        /// <summary>Wraps a connection that a player made to us.</summary>
        public TcpLink(Socket accepted)
        {
            socket = accepted;
            Alive = connected = true;
            Prepare();
        }

        public TcpLink(IPAddress address, int port)
        {
            socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            Alive = true;
            try
            {
                connecting = socket.BeginConnect(address, port, null, null);
            }
            catch (SocketException)
            {
                Close(); // For example an address that cannot be called, or no network at all.
            }
        }

        public void Send(byte[] message)
        {
            if (message.Length < 1 || message.Length > Wire.MaxMessage)
            {
                throw new ArgumentException("message size");
            }
            if (!Alive)
            {
                return;
            }
            if (outgoingCount + 2 + message.Length > MaxUnsent)
            {
                Close(); // The other side stopped reading.
                return;
            }
            outgoing[outgoingCount++] = (byte)message.Length;
            outgoing[outgoingCount++] = (byte)(message.Length >> 8);
            Buffer.BlockCopy(message, 0, outgoing, outgoingCount, message.Length);
            outgoingCount += message.Length;
            Flush();
        }

        public bool TryReceive(out byte[] message)
        {
            message = null;
            Flush();
            if (!Alive || !connected || !Fill(2))
            {
                return false;
            }
            int size = incoming[0] | incoming[1] << 8;
            if (size < 1 || size > Wire.MaxMessage)
            {
                Close();
                throw new ProtocolException("message size " + size + " is not allowed");
            }
            if (!Fill(2 + size))
            {
                return false;
            }
            message = Wire.Slice(incoming, 2, size);
            incomingCount = 0;
            return true;
        }

        public void Close()
        {
            Alive = false;
            socket.Close();
        }

        private void Prepare()
        {
            socket.Blocking = false;
            socket.NoDelay = true;
        }

        private bool Fill(int wanted)
        {
            while (incomingCount < wanted)
            {
                SocketError error;
                int count = socket.Receive(incoming, incomingCount, wanted - incomingCount, SocketFlags.None, out error);
                if (error == SocketError.WouldBlock)
                {
                    return false;
                }
                if (error != SocketError.Success || count == 0)
                {
                    Close();
                    return false;
                }
                incomingCount += count;
            }
            return true;
        }

        private void Flush()
        {
            if (!Alive || !connected && !FinishConnecting())
            {
                return;
            }
            while (outgoingCount > 0)
            {
                SocketError error;
                int count = socket.Send(outgoing, 0, outgoingCount, SocketFlags.None, out error);
                if (error == SocketError.WouldBlock)
                {
                    return;
                }
                if (error != SocketError.Success || count == 0)
                {
                    // What the other side sent before it closed can still be read, so reading decides the end.
                    outgoingCount = 0;
                    return;
                }
                outgoingCount -= count;
                Buffer.BlockCopy(outgoing, count, outgoing, 0, outgoingCount);
            }
        }

        private bool FinishConnecting()
        {
            if (!connecting.IsCompleted)
            {
                return false;
            }
            try
            {
                socket.EndConnect(connecting);
                Prepare();
                connected = true;
            }
            catch (SocketException)
            {
                Close();
            }
            return connected;
        }
    }
}
