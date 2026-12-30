using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace PersonalAI.Bridge
{
    // Takes lines of text from programs on this computer and answers each with one line. Nobody on another computer can connect.
    // Everything happens in Pump, without threads and without waiting, so the answers may use what belongs to Unity.
    internal sealed class LineServer : IDisposable
    {
        // Programs at the same time, bytes of a line, lines of each program in one pump, and bytes that are sent at once.
        private const int MostClients = 4, LongestLine = 16 * 1024, LinesAtOnce = 16, Part = 8 * 1024;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        private sealed class Client
        {
            public Socket Socket;
            public readonly byte[] Read = new byte[LongestLine];
            public int Filled;
            // The answer that is being sent. The next line has to wait for it.
            public byte[] Answer;
            public int Sent;
        }

        private readonly Socket listener;
        private readonly List<Client> clients = new List<Client>();
        private readonly Func<string, string> answer;

        public int Port => ((IPEndPoint)listener.LocalEndPoint).Port;
        public int Clients => clients.Count;

        // Answer gives null for something that is no request at all. Then the connection is closed. With port 0 a free one is taken.
        public LineServer(int port, Func<string, string> answer)
        {
            this.answer = answer;
            listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { Blocking = false };
            try
            {
                // Otherwise another program could take over the port on Windows.
                listener.ExclusiveAddressUse = true;
                listener.Bind(new IPEndPoint(IPAddress.Loopback, port));
                listener.Listen(MostClients);
            }
            catch
            {
                listener.Dispose();
                throw;
            }
        }

        public void Pump()
        {
            while (listener.Poll(0, SelectMode.SelectRead))
            {
                Socket socket;
                try
                {
                    socket = listener.Accept();
                }
                catch (SocketException)
                {
                    // It has gone again already.
                    break;
                }
                if (clients.Count == MostClients) socket.Dispose();
                else
                {
                    socket.Blocking = false;
                    socket.NoDelay = true;
                    clients.Add(new Client { Socket = socket });
                }
            }
            for (int i = clients.Count - 1; i >= 0; i--)
                if (!Serve(clients[i]))
                {
                    clients[i].Socket.Dispose();
                    clients.RemoveAt(i);
                }
        }

        // Returns whether the connection goes on.
        private bool Serve(Client client)
        {
            for (int i = 0; i < LinesAtOnce; i++)
            {
                if (!Send(client)) return false;
                if (client.Answer != null) return true;
                int end = Array.IndexOf(client.Read, (byte)'\n', 0, client.Filled);
                if (end < 0)
                {
                    if (client.Filled == LongestLine) return false;
                    int count = client.Socket.Receive(client.Read, client.Filled, LongestLine - client.Filled, SocketFlags.None, out var error);
                    if (error == SocketError.WouldBlock) return true;
                    if (error != SocketError.Success || count == 0) return false;
                    client.Filled += count;
                    continue;
                }
                string line;
                try
                {
                    line = Utf8.GetString(client.Read, 0, end);
                }
                catch (DecoderFallbackException)
                {
                    return false;
                }
                client.Filled -= end + 1;
                Buffer.BlockCopy(client.Read, end + 1, client.Read, 0, client.Filled);
                string reply = answer(line);
                if (reply == null) return false;
                client.Answer = Utf8.GetBytes(reply + "\n");
                client.Sent = 0;
            }
            return Send(client);
        }

        private static bool Send(Client client)
        {
            while (client.Answer != null)
            {
                // Unity's Send waits for ever when the other end does not read, even when it is told not to wait. So it is asked first
                // whether there is room, and only a little is sent at once.
                if (!client.Socket.Poll(0, SelectMode.SelectWrite)) return true;
                int count = client.Socket.Send(client.Answer, client.Sent, Math.Min(Part, client.Answer.Length - client.Sent), SocketFlags.None, out var error);
                if (count > 0) client.Sent += count;
                if (client.Sent == client.Answer.Length) client.Answer = null;
                else if (error == SocketError.WouldBlock || count == 0 && error == SocketError.Success) return true;
                else if (error != SocketError.Success) return false;
            }
            return true;
        }

        public void Dispose()
        {
            foreach (var client in clients) client.Socket.Dispose();
            clients.Clear();
            listener.Dispose();
        }
    }
}
