using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;

namespace CWMultiplayer.Net
{
    /// <summary>
    /// The conversation with one other player: handshake first, then the match. Call Update every frame.
    /// The guest speaks first, both prove they know the secret, and nothing else is accepted before that.
    /// When the connection is lost, the guest calls again for a while and the host keeps the seat. A new
    /// handshake then gives the session a new link, and what got lost on the way is sent again.
    /// </summary>
    public sealed class Session
    {
        // Loading a mission freezes the game, so a silent player gets a long time once connected.
        public const double HandshakeSeconds = 25;
        public const double SilenceSeconds = 90;
        public const double ReconnectSeconds = 60;
        public const double RedialSilenceSeconds = 20; // Some lost connections only show as silence.
        private const double RedialSeconds = 3;  // Steam needs two of these to forget the old connection.
        private const double AttemptSeconds = 10;
        private const int MaxKept = 1000;
        private const double MaxResumes = 10; // At once. After that, one in RedialSeconds.
        private const double PingSeconds = 2;
        private const int MaxEvents = 200;
        private const int MessagesPerUpdate = 200;
        // A frozen game's messages all arrive at once, hence the large allowance.
        private const double MessagesPerSecond = 40;
        private const double MessageAllowance = 40 * SilenceSeconds;

        private readonly bool isHost;
        private readonly byte[] key;
        private readonly Identity me;
        private readonly Func<double> clock;
        private readonly Func<ILink> redial; // Null if this side cannot call the other one.
        private readonly Queue<byte[][]> kept = new Queue<byte[][]>(); // Sent, but the other side has not confirmed it.
        private ILink link; // Null while the connection is lost.
        private byte[] resumeKey; // Shows that a caller is the player who was here before.
        private bool resuming; // Only makes a new link for a session that lost its own.
        private bool refused;
        private Session attempt;
        private double lostAt;
        private double nextAttempt;
        private double resumes = MaxResumes;
        private double resumedAt;
        private uint confirmed; // How many of the messages that are kept the other side has.
        private uint keptReceived;
        private bool awaitingCount; // After a reconnect, until the other side says what it has.
        private ILink redialedLink;
        private byte[] firstMessage;
        private byte[] myNonce = Wire.RandomBytes(Wire.NonceSize);
        private readonly double started;
        private readonly Queue<CombatEvent> events = new Queue<CombatEvent>();
        private bool startAsked;
        private int battleWon;
        private bool? answer;
        private BattleSettings startedBattle;
        private byte[] otherNonce;
        private Channel channel;
        private double lastReceived;
        private double lastPing;
        private double allowance = MessageAllowance;
        private double allowanceTime;

        /// <summary>Set by the host while another player has the seat.</summary>
        internal Session Seated;

        /// <summary>Stays true while the two are trying to reconnect.</summary>
        public bool Connected { get { return Peer != null && !Closed; } }

        public bool Reconnecting { get { return Connected && link == null; } }

        public int SecondsLeft { get { return (int)Math.Max(0, Math.Ceiling(lostAt + ReconnectSeconds - clock())); } }

        internal bool Resuming { get { return resuming; } }

        public bool Closed { get; private set; }

        /// <summary>Why it closed, as a sentence for the player.</summary>
        public string CloseReason { get; private set; }

        public Identity Peer { get; private set; }

        /// <summary>The mission the other player has loaded, or 0 when they are not in one.</summary>
        public int PeerMission { get; private set; }

        public LobbyState PeerLobby { get; private set; }

        /// <summary>For the host: what the guest suggested last and is waiting to hear about. Map 0 if nothing.</summary>
        public Suggestion PeerSuggestion { get; private set; }

        /// <summary>For the guest: the suggestion that the host has not answered yet. Map 0 if there is none.</summary>
        public Suggestion MySuggestion { get; private set; }

        public SubState PeerState { get; private set; }

        /// <summary>Goes up with every position received in the current mission; 0 when there is none.</summary>
        public int PeerStateCount { get; private set; }

        /// <summary>Every weapon the other player has in the water. One that is missing has ended.</summary>
        public WeaponState[] PeerWeapons { get; private set; }

        /// <summary>What the other game last said about the enemies of a battle fought together.</summary>
        public EnemyReport PeerEnemies { get; private set; }

        /// <summary>Goes up with every such report in the current mission; 0 when there is none.</summary>
        public int PeerEnemiesCount { get; private set; }

        /// <param name="redial">For the guest: makes a new link to the host, or null if that is not possible now.</param>
        public Session(ILink link, bool isHost, byte[] secret, Identity me, Func<double> clock, Func<ILink> redial)
            : this(link, isHost, me, clock, Wire.Key(secret))
        {
            this.redial = redial;
        }

        private Session(ILink link, bool isHost, Identity me, Func<double> clock, byte[] key)
        {
            this.link = link;
            this.isHost = isHost;
            this.me = me;
            this.clock = clock;
            this.key = key;
            PeerWeapons = new WeaponState[0];
            PeerEnemies = new EnemyReport { Enemies = new EnemyState[0] };
            started = lastReceived = allowanceTime = clock();
            if (!isHost)
            {
                link.Send(Wire.PackHello(myNonce));
            }
        }

        public void Update()
        {
            if (Closed)
            {
                return;
            }
            if (link == null)
            {
                Reconnect();
                return;
            }
            try
            {
                byte[] message;
                for (int i = 0; i < MessagesPerUpdate && !Closed && TryReceive(out message); i++)
                {
                    lastReceived = clock();
                    CountMessage();
                    if (Connected && isHost && Wire.IsHello(message))
                    {
                        // Through Steam, a guest who lost the connection calls again on the same link.
                        redialedLink = link;
                        firstMessage = message;
                        link = null;
                        Lose();
                        return;
                    }
                    Handle(message);
                    if (resuming && Connected)
                    {
                        return; // The rest is for the session that takes this link over.
                    }
                }
            }
            catch (ProtocolException e)
            {
                End("The connection was closed because of a bad message: " + e.Message + ".");
            }
            if (Closed)
            {
                return;
            }
            double now = clock();
            if (!link.Alive && Connected && (isHost || redial != null))
            {
                Lose();
            }
            else if (!link.Alive)
            {
                End(Connected ? Peer.Name + " disconnected."
                    : isHost ? "A player gave up while connecting."
                    : "Could not reach the host. Check that they are still hosting.");
            }
            else if (channel == null && now - started > (resuming ? AttemptSeconds : HandshakeSeconds))
            {
                End(isHost ? "A player did not finish connecting." : "The host did not answer.");
            }
            else if (channel != null && redial != null && now - lastReceived > RedialSilenceSeconds)
            {
                Lose();
            }
            else if (channel != null && now - lastReceived > SilenceSeconds)
            {
                End("Lost the connection to " + Peer.Name + ".");
            }
            else if (channel != null && now - lastPing > PingSeconds)
            {
                Ping();
            }
        }

        private bool TryReceive(out byte[] message)
        {
            message = firstMessage;
            firstMessage = null;
            return message != null || link.TryReceive(out message);
        }

        private void Ping()
        {
            lastPing = clock();
            Send(Kind.Ping, BitConverter.GetBytes(keptReceived));
        }

        private void Lose()
        {
            if (link != null)
            {
                link.Close();
                link = null;
            }
            lostAt = clock();
            nextAttempt = lostAt + RedialSeconds;
        }

        private void Reconnect()
        {
            double now = clock();
            if (now - lostAt > ReconnectSeconds)
            {
                End("Lost the connection to " + Peer.Name + ".");
                return;
            }
            if (redial == null)
            {
                return; // The host waits to be called.
            }
            if (attempt == null)
            {
                ILink fresh = now >= nextAttempt ? redial() : null;
                if (fresh == null)
                {
                    return;
                }
                attempt = new Session(fresh, false, me, clock, key) { resuming = true, resumeKey = resumeKey };
            }
            attempt.Update();
            if (attempt.Connected)
            {
                TakeOver(attempt);
            }
            else if (attempt.refused)
            {
                End("Lost the connection to " + Peer.Name + ". " + attempt.CloseReason);
            }
            else if (attempt.Closed)
            {
                attempt = null;
                nextAttempt = now + RedialSeconds;
            }
        }

        /// <summary>Carries on over the link of another session, which has done its handshake.</summary>
        internal void TakeOver(Session other)
        {
            // Each time costs a connection, a line in the log and all the kept messages.
            double now = clock();
            resumes = Math.Min(MaxResumes, resumes + (now - resumedAt) / RedialSeconds);
            resumedAt = now;
            if (resumes < 1)
            {
                End("The connection to " + Peer.Name + " was lost too often.");
                other.End(CloseReason);
                return;
            }
            resumes -= 1;
            if (link != null && link != other.link)
            {
                link.Close(); // This side had not noticed yet that it was lost.
            }
            link = other.link;
            channel = other.channel;
            attempt = null;
            lastReceived = now;
            awaitingCount = true;
            Ping();
        }

        /// <summary>For the host: a session for the guest who called again on the old link, or null.</summary>
        internal Session TakeRedialed()
        {
            if (redialedLink == null)
            {
                return null;
            }
            Session session = new Session(redialedLink, true, me, clock, key) { firstMessage = firstMessage };
            redialedLink = null;
            firstMessage = null;
            return session;
        }

        /// <summary>The other side has this many of the messages that are kept. After a reconnect it gets the rest.</summary>
        private void Confirm(uint count)
        {
            uint more = unchecked(count - confirmed);
            if (more > kept.Count)
            {
                throw new ProtocolException("confirms messages that were never sent");
            }
            confirmed = count;
            for (; more > 0; more--)
            {
                kept.Dequeue();
            }
            if (awaitingCount)
            {
                awaitingCount = false;
                foreach (byte[][] message in kept)
                {
                    link.Send(channel.Seal((Kind)message[0][0], message[1]));
                }
            }
        }

        /// <summary>Whether a message must arrive even if the connection is lost. The others are soon replaced by newer ones.</summary>
        private static bool IsKept(Kind kind)
        {
            return kind != Kind.State && kind != Kind.Weapons && kind != Kind.Enemies && kind != Kind.Ping && kind != Kind.Leave;
        }

        private static byte[] ResumeProof(byte[] resumeKey, byte[] hostNonce, byte[] guestNonce)
        {
            return resumeKey == null ? new byte[Wire.ProofSize] : Wire.Mac(resumeKey, "resume", hostNonce, guestNonce);
        }

        public void SendMission(int mission)
        {
            Send(Kind.Mission, BitConverter.GetBytes(mission));
        }

        public void SendLobby(LobbyState state)
        {
            Send(Kind.Lobby, state.Pack());
        }

        /// <summary>For the host only: tells the guest's game to load the duel sent last.</summary>
        public void SendStart()
        {
            PeerSuggestion = new Suggestion(); // Too late for it.
            Send(Kind.Start, new byte[0]);
        }

        /// <summary>For the guest only: asks the host to play this instead.</summary>
        public void SendSuggestion(Suggestion suggestion)
        {
            MySuggestion = suggestion;
            Send(Kind.Suggestion, suggestion.Pack());
        }

        /// <summary>For the host only.</summary>
        public void AnswerSuggestion(bool accepted)
        {
            PeerSuggestion = new Suggestion();
            Send(Kind.Answer, BitConverter.GetBytes(accepted));
        }

        /// <summary>For the guest: whether the host answered since the last call, and how.</summary>
        public bool TryTakeAnswer(out bool accepted)
        {
            accepted = answer == true;
            bool answered = answer != null;
            answer = null;
            return answered;
        }

        /// <summary>For the guest: whether the host started a duel since the last call, and which.</summary>
        public bool TryTakeStart(out BattleSettings duel)
        {
            duel = startedBattle;
            bool asked = startAsked;
            startAsked = false;
            return asked;
        }

        public void SendState(SubState state)
        {
            Send(Kind.State, state.Pack());
        }

        public void SendWeapons(WeaponState[] weapons)
        {
            Send(Kind.Weapons, WeaponState.Pack(weapons));
        }

        public void SendEvent(CombatEvent e)
        {
            Send(e.Kind, e.Pack());
        }

        public void SendEnemies(EnemyReport report)
        {
            Send(Kind.Enemies, report.Pack());
        }

        /// <summary>For the guest: tells the host that every enemy of this battle of the campaign is sunk.</summary>
        public void SendBattleWon(int battle)
        {
            Send(Kind.BattleWon, new[] { (byte)battle });
        }

        /// <summary>For the host: the battle that the guest has won since the last call, or 0.</summary>
        public int TakeBattleWon()
        {
            int battle = battleWon;
            battleWon = 0;
            return battle;
        }

        public bool TryNextEvent(out CombatEvent e)
        {
            e = events.Count > 0 ? events.Dequeue() : new CombatEvent();
            return e.Kind != 0;
        }

        public void Leave()
        {
            if (Connected)
            {
                Send(Kind.Leave, new byte[0]);
            }
            End("You left the session.");
        }

        private void Send(Kind kind, byte[] body)
        {
            if (!Connected)
            {
                return;
            }
            bool keep = IsKept(kind);
            if (keep)
            {
                kept.Enqueue(new[] { new[] { (byte)kind }, body });
                if (kept.Count > MaxKept)
                {
                    End(Peer.Name + "'s game does not confirm what it receives.");
                    return;
                }
            }
            if (link != null && !(keep && awaitingCount))
            {
                link.Send(channel.Seal(kind, body));
            }
        }

        private void End(string reason)
        {
            if (!Closed)
            {
                Closed = true;
                CloseReason = reason;
                foreach (ILink open in new[] { link, redialedLink })
                {
                    if (open != null)
                    {
                        open.Close();
                    }
                }
                if (attempt != null)
                {
                    attempt.End(reason);
                }
            }
        }

        private void CountMessage()
        {
            allowance = Math.Min(MessageAllowance, allowance + (lastReceived - allowanceTime) * MessagesPerSecond);
            allowanceTime = lastReceived;
            allowance -= 1;
            if (allowance < 0)
            {
                throw new ProtocolException("too many messages");
            }
        }

        private void Handle(byte[] message)
        {
            if (channel != null)
            {
                byte[] body;
                HandleSealed(channel.Open(message, out body), body);
                return;
            }
            if (message.Length == 0)
            {
                throw new ProtocolException("empty message");
            }
            Kind kind = (Kind)message[0];
            byte[] content = Wire.Slice(message, 1, message.Length - 1);
            if (resuming && !isHost && otherNonce == null
                && !(kind == Kind.Challenge && content.Length == Wire.NonceSize) && !(kind == Kind.Reject && content.Length == 1))
            {
                return; // Through Steam, the last messages from before the reconnect can still arrive.
            }
            if (isHost && kind == Kind.Hello)
            {
                if (otherNonce != null)
                {
                    myNonce = Wire.RandomBytes(Wire.NonceSize); // They start again. A nonce is never used twice.
                }
                if (Wire.UnpackHello(content, out otherNonce) != Wire.Version)
                {
                    Refuse(Refusal.OtherVersion);
                    return;
                }
                link.Send(Wire.Message(Kind.Challenge, myNonce));
            }
            else if (isHost && kind == Kind.Join && otherNonce != null)
            {
                Admit(content);
            }
            else if (!isHost && kind == Kind.Challenge && otherNonce == null)
            {
                if (content.Length != Wire.NonceSize)
                {
                    throw new ProtocolException("challenge has the wrong size");
                }
                otherNonce = content;
                byte[] mine = Wire.PackIdentity(Kind.Join, me, key, otherNonce, myNonce);
                link.Send(Wire.Message(Kind.Join, ResumeProof(resumeKey, otherNonce, myNonce),
                    Wire.Slice(mine, 1, mine.Length - 1)));
            }
            else if (!isHost && kind == Kind.Welcome && otherNonce != null)
            {
                bool proven;
                Identity host = Wire.UnpackIdentity(Kind.Welcome, content, key, otherNonce, myNonce, out proven);
                if (!proven)
                {
                    throw new ProtocolException("the host does not know the session's secret");
                }
                Start(host, otherNonce, myNonce);
            }
            else if (!isHost && kind == Kind.Reject && content.Length == 1)
            {
                refused = true;
                End(Explain((Refusal)content[0]));
            }
            else if (!isHost && kind == Kind.Reject && content.Length > 1 && otherNonce != null)
            {
                bool proven;
                Identity host = Wire.UnpackIdentity(Kind.Reject, Wire.Slice(content, 1, content.Length - 1), key,
                    otherNonce, myNonce, out proven);
                if (!proven)
                {
                    throw new ProtocolException("the host does not know the session's secret");
                }
                refused = true;
                End("Could not join. " + ExplainDifference((Refusal)content[0], host));
            }
            else
            {
                throw new ProtocolException("unexpected message");
            }
        }

        private void Admit(byte[] content)
        {
            bool proven;
            byte[] proof = Wire.Slice(content, 0, Wire.ProofSize);
            Identity guest = Wire.UnpackIdentity(Kind.Join,
                Wire.Slice(content, Wire.ProofSize, content.Length - Wire.ProofSize), key, myNonce, otherNonce, out proven);
            resuming = proven && Seated != null
                && Wire.SameBytes(proof, ResumeProof(Seated.resumeKey, myNonce, otherNonce));
            Refusal refusal = !proven ? Refusal.WrongCode
                : !resuming && !Wire.SameBytes(proof, new byte[Wire.ProofSize]) ? Refusal.TooLate
                : !resuming && Seated != null ? Refusal.Full
                : !Wire.SameBytes(guest.GameCode, me.GameCode) ? Refusal.OtherGameCode
                : !Wire.SameBytes(guest.GameData, me.GameData) ? Refusal.OtherGameData
                : Refusal.None;
            if (refusal != Refusal.None)
            {
                if (refusal == Refusal.OtherGameCode || refusal == Refusal.OtherGameData)
                {
                    // They know the secret, so they may see what this game has installed.
                    byte[] mine = Wire.PackIdentity(Kind.Reject, me, key, myNonce, otherNonce);
                    link.Send(Wire.Message(Kind.Reject, new[] { (byte)refusal }, Wire.Slice(mine, 1, mine.Length - 1)));
                    End(guest.Name + " could not join. " + ExplainDifference(refusal, guest));
                    return;
                }
                Refuse(refusal);
                return;
            }
            link.Send(Wire.PackIdentity(Kind.Welcome, me, key, myNonce, otherNonce));
            Start(guest, myNonce, otherNonce);
        }

        private void Start(Identity other, byte[] hostNonce, byte[] guestNonce)
        {
            Peer = other;
            channel = new Channel(key, hostNonce, guestNonce, isHost);
            if (resumeKey == null)
            {
                resumeKey = Wire.Mac(key, "resume key", hostNonce, guestNonce);
            }
        }

        private void HandleSealed(Kind kind, byte[] body)
        {
            if (IsKept(kind))
            {
                keptReceived++;
            }
            switch (kind)
            {
                case Kind.State:
                    SubState state = SubState.Unpack(body);
                    if (PeerMission != 0)
                    {
                        PeerState = state;
                        PeerStateCount++;
                    }
                    break;
                case Kind.Mission:
                    if (body.Length != 4)
                    {
                        throw new ProtocolException("mission message has the wrong size");
                    }
                    PeerMission = BitConverter.ToInt32(body, 0);
                    PeerStateCount = 0;
                    PeerWeapons = new WeaponState[0];
                    PeerEnemies = new EnemyReport { Enemies = new EnemyState[0] };
                    PeerEnemiesCount = 0;
                    events.Clear();
                    break;
                case Kind.Weapons:
                    WeaponState[] weapons = WeaponState.Unpack(body);
                    if (PeerMission != 0)
                    {
                        PeerWeapons = weapons;
                    }
                    break;
                case Kind.Enemies:
                    EnemyReport report = EnemyReport.Unpack(body);
                    if (isHost && report.GuestCommands != 0)
                    {
                        throw new ProtocolException("only the host decides who commands the enemies");
                    }
                    if (PeerMission != 0)
                    {
                        PeerEnemies = report;
                        PeerEnemiesCount++;
                    }
                    break;
                case Kind.BattleWon:
                    if (!isHost || body.Length != 1)
                    {
                        throw new ProtocolException("unexpected battle result");
                    }
                    battleWon = body[0];
                    break;
                case Kind.WeaponGone:
                case Kind.Countermeasure:
                case Kind.Damage:
                case Kind.Marker:
                    CombatEvent e = CombatEvent.Unpack(kind, body);
                    if (events.Count >= MaxEvents)
                    {
                        throw new ProtocolException("too many events at once");
                    }
                    if (PeerMission != 0)
                    {
                        events.Enqueue(e);
                    }
                    break;
                case Kind.Lobby:
                    PeerLobby = LobbyState.Unpack(body);
                    break;
                case Kind.Start:
                    if (isHost || body.Length != 0)
                    {
                        throw new ProtocolException("unexpected start message");
                    }
                    MySuggestion = new Suggestion();
                    startAsked = true;
                    startedBattle = PeerLobby.Battle;
                    break;
                case Kind.Suggestion:
                    if (!isHost)
                    {
                        throw new ProtocolException("only the guest makes suggestions");
                    }
                    PeerSuggestion = Suggestion.Unpack(body);
                    break;
                case Kind.Answer:
                    if (isHost || body.Length != 1)
                    {
                        throw new ProtocolException("unexpected answer");
                    }
                    bool accepted = Wire.YesNo(body, 0);
                    if (MySuggestion.Map != 0)
                    {
                        answer = accepted;
                        MySuggestion = new Suggestion();
                    }
                    break;
                case Kind.Ping:
                    if (body.Length != 4)
                    {
                        throw new ProtocolException("ping has the wrong size");
                    }
                    Confirm(BitConverter.ToUInt32(body, 0));
                    break;
                case Kind.Leave:
                    End(Peer.Name + " left the session.");
                    break;
                default:
                    throw new ProtocolException("unknown message type");
            }
        }

        private void Refuse(Refusal refusal)
        {
            link.Send(Wire.Message(Kind.Reject, new[] { (byte)refusal }));
            End("Refused a player: " + ExplainToHost(refusal));
        }

        private static string ExplainToHost(Refusal refusal)
        {
            switch (refusal)
            {
                case Refusal.WrongCode: return "wrong join code.";
                case Refusal.Full: return "the session is full.";
                case Refusal.TooLate: return "they called again too late.";
                default: return "they have a different version of this mod.";
            }
        }

        private string ExplainDifference(Refusal refusal, Identity other)
        {
            string packs = Modpack.Compare(me.Packs, other.Packs, other.Name);
            if (packs.Length > 0)
            {
                return "You and " + other.Name + " need the same modpacks." + packs;
            }
            return refusal == Refusal.OtherGameCode
                ? "You have the same mod files as " + other.Name + ", but a different game version, or DotMod is only half "
                    + "installed on one side. Run the installer on both."
                : "Your mod files differ from " + other.Name + "'s.";
        }

        private static string Explain(Refusal refusal)
        {
            switch (refusal)
            {
                case Refusal.WrongCode: return "The join code is wrong or from an older session.";
                case Refusal.Full: return "The session already has two players.";
                case Refusal.TooLate: return "The host did not wait any longer. Join again.";
                case Refusal.OtherVersion: return "The host has a different version of this mod.";
                default: return "The host refused the connection.";
            }
        }
    }

    /// <summary>Waits for a friend, over a direct connection or a link that Steam made.</summary>
    public sealed class HostedSession
    {
        public const int MaxConnecting = 16;
        public const int MaxPerAddress = 4; // So that one stranger cannot keep everyone else out.
        private const int AcceptsPerUpdate = 8;

        private readonly byte[] secret;
        private readonly Identity me;
        private readonly Func<double> clock;
        private readonly LimitedReports refused;
        private readonly LimitedReports joinedAndLeft;
        private readonly TcpListener listener;
        private readonly List<Visitor> connecting = new List<Visitor>();

        private struct Visitor
        {
            public Session Session;
            public IPAddress Address; // Null when Steam made the link.
        }

        /// <summary>The friend who joined, or null while waiting.</summary>
        public Session Guest { get; private set; }

        /// <summary>0 if no port could be opened on this PC. Steam invites still work then.</summary>
        public int Port { get; private set; }

        public HostedSession(int preferredPort, byte[] secret, Identity me, Func<double> clock, Action<string> report)
        {
            this.secret = secret;
            this.me = me;
            this.clock = clock;
            refused = new LimitedReports(report, clock);
            joinedAndLeft = new LimitedReports(report, clock);
            foreach (int port in new[] { preferredPort, 0 })
            {
                try
                {
                    listener = new TcpListener(IPAddress.Any, port);
                    listener.Start(MaxConnecting);
                    Port = ((IPEndPoint)listener.LocalEndpoint).Port;
                    return;
                }
                catch (SocketException)
                {
                    listener = null; // Taken by another program. Port 0 lets Windows choose a free one.
                }
            }
        }

        /// <summary>
        /// Starts the handshake on a link that Steam made. Strangers on the open port cannot use up the places
        /// for these. Drops the link when too many are waiting already.
        /// </summary>
        public void Add(ILink link)
        {
            Add(link, null, MaxPerAddress);
        }

        private void Add(ILink link, IPAddress address, int limit)
        {
            if (connecting.FindAll(other => Equals(other.Address, address)).Count >= limit)
            {
                link.Close();
                return;
            }
            connecting.Add(new Visitor { Session = new Session(link, true, secret, me, clock, null), Address = address });
        }

        private void Accept()
        {
            // Limited, so that a flood of connections cannot hold up the game.
            for (int i = 0; i < AcceptsPerUpdate && listener != null && listener.Pending(); i++)
            {
                Socket socket = null;
                try
                {
                    socket = listener.AcceptSocket();
                    IPAddress address = ((IPEndPoint)socket.RemoteEndPoint).Address;
                    bool full = connecting.FindAll(other => other.Address != null).Count >= MaxConnecting;
                    Add(new TcpLink(socket), address, full ? 0 : MaxPerAddress);
                }
                catch (SocketException)
                {
                    // They hung up before we answered.
                    if (socket != null)
                    {
                        socket.Close();
                    }
                }
            }
        }

        public void Update()
        {
            Accept();
            for (int i = connecting.Count - 1; i >= 0; i--)
            {
                Session session = connecting[i].Session;
                session.Seated = Guest;
                session.Update();
                if (session.Closed || session.Connected)
                {
                    connecting.RemoveAt(i);
                }
                if (session.Closed)
                {
                    refused.Add(session.CloseReason);
                }
                else if (session.Connected && session.Resuming)
                {
                    Guest.TakeOver(session);
                }
                else if (session.Connected)
                {
                    Guest = session;
                    joinedAndLeft.Add(session.Peer.Name + " joined.");
                }
            }
            if (Guest != null)
            {
                Guest.Update();
                Session redialed = Guest.TakeRedialed();
                if (redialed != null)
                {
                    connecting.Add(new Visitor { Session = redialed });
                }
                if (Guest.Closed)
                {
                    joinedAndLeft.Add(Guest.CloseReason);
                    Guest = null;
                }
            }
        }

        public void Stop()
        {
            if (listener != null)
            {
                listener.Stop();
            }
            foreach (Visitor visitor in connecting)
            {
                visitor.Session.Leave();
            }
            connecting.Clear();
            if (Guest != null)
            {
                Guest.Leave();
                Guest = null;
            }
        }
    }

    /// <summary>
    /// Passes messages on until they come too fast. Others decide how often they connect, and must not be able
    /// to fill the log file or cover up the messages the player needs to see.
    /// </summary>
    internal sealed class LimitedReports
    {
        private const double Burst = 20;
        private const double SecondsPerReport = 10;

        private readonly Action<string> report;
        private readonly Func<double> clock;
        private double allowance = Burst;
        private double last;

        internal LimitedReports(Action<string> report, Func<double> clock)
        {
            this.report = report;
            this.clock = clock;
            last = clock();
        }

        internal void Add(string text)
        {
            double now = clock();
            allowance = Math.Min(Burst, allowance + (now - last) / SecondsPerReport);
            last = now;
            if (allowance < 1)
            {
                return;
            }
            allowance -= 1;
            report(allowance < 1 ? text + " There are many of these, so some are not shown." : text);
        }
    }
}
