using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace CompanionStrip
{
    /// <summary>What Companion currently shows on one button.</summary>
    public sealed class ButtonState
    {
        public int Index;
        public string Type = "BUTTON";
        public string Text = "";
        public string Color;
        public string TextColor;
        public bool Pressed;
    }

    /// <summary>
    /// Reads button labels and colours through Companion's Satellite button
    /// subscriptions (Companion 4.3+). The HTTP API cannot read labels.
    /// </summary>
    public sealed class SatelliteClient : IDisposable
    {
        private const string SubPrefix = "strip/";

        private readonly Config config;
        private readonly object writeLock = new object();
        private readonly ManualResetEvent stop = new ManualResetEvent(false);
        private TcpClient tcp;
        private StreamWriter writer;

        public event Action<ButtonState> StateChanged;
        /// <summary>(live, message). When not live, previously received labels are stale.</summary>
        public event Action<bool, string> StatusChanged;

        public SatelliteClient(Config config)
        {
            this.config = config;
        }

        public void Start()
        {
            new Thread(Run) { IsBackground = true, Name = "satellite" }.Start();
        }

        public void Dispose()
        {
            stop.Set();
            CloseConnection();
        }

        private void Run()
        {
            while (!stop.WaitOne(0))
            {
                string reason = "Connection closed";
                try
                {
                    ReadSession();
                }
                catch (Exception e)
                {
                    reason = e.GetBaseException().Message;
                }
                CloseConnection();
                if (stop.WaitOne(0)) break;
                Report(false, "No labels from " + config.Host + ":" + config.SatellitePort + " - " + reason);
                stop.WaitOne(2000);
            }
        }

        private void ReadSession()
        {
            var client = new TcpClient();
            tcp = client;
            if (!client.ConnectAsync(config.Host, config.SatellitePort).Wait(3000))
                throw new TimeoutException("Connect timed out");
            if (stop.WaitOne(0)) return;

            var stream = client.GetStream();
            stream.ReadTimeout = 8000;
            stream.WriteTimeout = 3000;
            var utf8 = new UTF8Encoding(false);
            var reader = new StreamReader(stream, utf8);
            lock (writeLock) writer = new StreamWriter(stream, utf8) { NewLine = "\n", AutoFlush = true };

            using (new Timer(_ => Send("PING strip"), null, 2000, 2000))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                    Handle(line);
            }
        }

        private void Handle(string line)
        {
            Dictionary<string, string> args;
            string command = Parse(line, out args);
            string value;

            if (command == "PING")
            {
                Send("PONG" + line.Substring(4));
            }
            else if (command == "BEGIN")
            {
                Version api;
                if (args.TryGetValue("ApiVersion", out value) && Version.TryParse(value, out api) && api < new Version(1, 10))
                    Report(false, "Labels need Companion 4.3 or newer (Satellite API " + value + " found)");
            }
            else if (command == "CAPS")
            {
                if (args.TryGetValue("SUBSCRIPTIONS", out value) && IsTrue(value))
                {
                    for (int i = 0; i < Config.ButtonCount; i++)
                        Send("ADD-SUB SUBID=" + SubPrefix + i + " LOCATION=" + config.Location(i) + " TEXT=true COLORS=hex");
                    Report(true, "Connected to Companion");
                }
                else
                {
                    Report(false, "No labels: in Companion, turn on Settings > Protocols > Satellite > Enable Button Subscriptions API");
                }
            }
            else if (command == "SUB-STATE")
            {
                int index;
                if (!args.TryGetValue("SUBID", out value) || !value.StartsWith(SubPrefix)) return;
                if (!int.TryParse(value.Substring(SubPrefix.Length), out index)) return;
                if (index < 0 || index >= Config.ButtonCount) return;

                var state = new ButtonState { Index = index };
                if (args.TryGetValue("TYPE", out value)) state.Type = value;
                if (args.TryGetValue("TEXT", out value)) state.Text = DecodeText(value);
                if (args.TryGetValue("COLOR", out value)) state.Color = value;
                if (args.TryGetValue("TEXTCOLOR", out value)) state.TextColor = value;
                if (args.TryGetValue("PRESSED", out value)) state.Pressed = IsTrue(value);
                var handler = StateChanged;
                if (handler != null) handler(state);
            }
            else if (command == "ADD-SUB" && line.Contains(" ERROR"))
            {
                args.TryGetValue("MESSAGE", out value);
                Report(true, "Companion rejected a subscription: " + value);
            }
        }

        private static bool IsTrue(string value)
        {
            return value == "1" || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
        }

        private static string DecodeText(string value)
        {
            try
            {
                // Companion labels write line breaks as a literal backslash-n.
                return Encoding.UTF8.GetString(Convert.FromBase64String(value)).Replace("\\n", "\n");
            }
            catch (FormatException)
            {
                return "";
            }
        }

        /// <summary>Splits "COMMAND KEY=value KEY2="quoted value"".</summary>
        private static string Parse(string line, out Dictionary<string, string> args)
        {
            var tokens = new List<string>();
            var current = new StringBuilder();
            bool quoted = false;
            foreach (char c in line)
            {
                if (c == '"') quoted = !quoted;
                else if (c == ' ' && !quoted)
                {
                    if (current.Length > 0) tokens.Add(current.ToString());
                    current.Length = 0;
                }
                else current.Append(c);
            }
            if (current.Length > 0) tokens.Add(current.ToString());

            args = new Dictionary<string, string>();
            for (int i = 1; i < tokens.Count; i++)
            {
                // Split on the first '=' only: base64 values end in '='.
                int eq = tokens[i].IndexOf('=');
                if (eq > 0) args[tokens[i].Substring(0, eq)] = tokens[i].Substring(eq + 1);
            }
            return tokens.Count > 0 ? tokens[0] : "";
        }

        private void Send(string line)
        {
            lock (writeLock)
            {
                try
                {
                    if (writer != null) writer.WriteLine(line);
                }
                catch (Exception e) when (e is IOException || e is ObjectDisposedException)
                {
                    // The read loop notices the broken connection and reconnects.
                }
            }
        }

        private void Report(bool live, string message)
        {
            var handler = StatusChanged;
            if (handler != null && !stop.WaitOne(0)) handler(live, message);
        }

        private void CloseConnection()
        {
            // Closing the socket first unblocks a write that holds the lock.
            var client = tcp;
            if (client != null) client.Close();
            lock (writeLock) writer = null;
        }
    }
}
