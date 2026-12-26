using System;
using System.IO;
using System.Net;
using System.Threading;
using CWMultiplayer.Net;
using UnityEngine;

namespace CWMultiplayer.Probe
{
    /// <summary>Hosting, joining, and what the two games tell each other during a mission.</summary>
    internal sealed class Multiplayer
    {
        private const int PreferredPort = 27541;
        private const float SendSeconds = 0.1f;
        private const float DamageSeconds = 2f;
        private const int SingleMissions = 1000;
        private const int Training = 2000;
        private const int CustomDuels = 3000;
        private const int NotShared = -1;

        private readonly Action<string> report;
        private readonly SteamFriends steam;
        private readonly byte[] gameCode = typeof(Vessel).Module.ModuleVersionId.ToByteArray();
        private volatile byte[] gameData;
        private volatile string gameDataError;
        private HostedSession hosted;
        private PortOpener opener;
        private byte[] secret;
        private Session joined;
        private SimulatedFriend simulated;
        private Session announcedTo;
        private Lobby lobby = new Lobby(true);
        private bool wasBackground;
        private bool startPressed;
        private bool battlePressed;
        private int mission;
        private int warnedMission;
        private float nextSend;
        private float nextDamage;
        private bool reportedSinking;
        private bool fought; // Both players have been in this battle together.
        private readonly MatchEnd ending = new MatchEnd();

        internal readonly Campaign Campaign;

        internal Multiplayer(Action<string> report, SteamFriends steam, Campaign campaign)
        {
            Campaign = campaign;
            this.report = report;
            this.steam = steam;
            steam.FriendArrived = link => { if (hosted != null) { hosted.Add(link); } else { link.Close(); } };
            steam.InviteAccepted = (link, key) => Join(link, key);
            string assets = Application.streamingAssetsPath;
            Thread reader = new Thread(() =>
            {
                try
                {
                    gameData = GameFiles.Hash(assets);
                }
                catch (Exception e)
                {
                    gameDataError = "Could not read the game's data files: " + e.Message;
                }
            });
            reader.IsBackground = true;
            reader.Start();
        }

        internal bool Hosting { get { return hosted != null; } }

        internal bool Joining { get { return joined != null; } }

        internal bool Simulating { get { return simulated != null; } }

        /// <summary>The simulated friend's sub, which the host picks for it.</summary>
        internal void PickSimulatedSub(int sub)
        {
            simulated.Sub = sub;
        }

        internal bool SteamReady { get { return steam.Ready; } }

        internal Lobby Lobby { get { return lobby; } }

        /// <summary>Whether the player is looking at the multiplayer page. The page keeps this up to date.</summary>
        internal bool PageOpen { get; set; }

        /// <summary>The other player, or null while there is none.</summary>
        internal Session Friend
        {
            get
            {
                Session session = hosted != null ? hosted.Guest : joined;
                return session != null && session.Connected ? session : null;
            }
        }

        internal PortOpener.Result Router { get { return opener == null ? PortOpener.Result.Refused : opener.State; } }

        internal int Port { get { return hosted.Port; } }

        /// <summary>The code to give away. A hand-typed public address wins over what the router said.</summary>
        internal string Code(string typedAddress)
        {
            IPAddress address;
            if (hosted.Port == 0)
            {
                return string.Empty;
            }
            if (!TryPublicAddress(typedAddress, out address))
            {
                address = Router == PortOpener.Result.Open ? opener.PublicAddress
                    : PortOpener.LocalAddress(IPAddress.Parse("192.0.2.1")); // Reserved for examples: nothing is sent.
            }
            return new JoinCode(address, hosted.Port, secret).ToString();
        }

        internal static bool TryPublicAddress(string text, out IPAddress address)
        {
            text = (text ?? string.Empty).Trim();
            return IPAddress.TryParse(text, out address) && address.ToString() == text && PortOpener.IsPublic(address);
        }

        internal void Host()
        {
            Identity me;
            if (!TryIdentify(out me))
            {
                return;
            }
            Leave();
            secret = Wire.RandomBytes(JoinCode.SecretSize);
            hosted = new HostedSession(PreferredPort, secret, me, Clock, report);
            lobby = new Lobby(true);
            opener = hosted.Port == 0 ? null : new PortOpener(hosted.Port);
            steam.Host(secret);
            Begin();
            report("Hosting. Invite a friend.");
        }

        internal void Join(string code)
        {
            JoinCode parsed;
            if (!JoinCode.TryParse(code, out parsed))
            {
                report("That join code is not complete or has a typing mistake.");
                return;
            }
            Join(new TcpLink(parsed.Address, parsed.Port), parsed.Secret);
        }

        internal void Invite()
        {
            steam.Invite();
        }

        internal void Simulate()
        {
            Identity me;
            if (hosted != null && hosted.Port != 0 && simulated == null && TryIdentify(out me))
            {
                simulated = new SimulatedFriend(hosted.Port, secret, me, Clock,
                    () => SharedWeapons.TorpedoFor(RemoteSub.Body),
                    () => RemoteSub.Body == null ? -1 : RemoteSub.Body.databaseshipdata.noiseMakerID);
                simulated.Sub = Duels.DefaultSub(false);
            }
        }

        internal void Leave()
        {
            LeaveSession();
            steam.LeaveLobby();
        }

        private void LeaveSession()
        {
            if (simulated != null)
            {
                simulated.Stop();
                simulated = null;
            }
            if (joined != null)
            {
                joined.Leave();
                joined = null;
                Application.runInBackground = wasBackground;
            }
            if (hosted != null)
            {
                hosted.Stop();
                hosted = null;
                Application.runInBackground = wasBackground;
            }
            if (opener != null)
            {
                opener.Stop();
                opener = null;
            }
        }

        internal void Quit()
        {
            PortOpener router = opener;
            Leave();
            if (router != null)
            {
                router.Wait(2000);
            }
        }

        internal void MissionLoaded()
        {
            mission = Campaign.BattleLoaded() ? NotShared : Duels.Loading != 0 ? CustomDuels + Duels.Loading : CurrentMission();
            Duels.Loaded();
            warnedMission = 0;
            announcedTo = null;
            reportedSinking = fought = false;
            ending.Cancel();
            RemoteSub.Forget();
            SharedWeapons.Forget();
            if (Friend == null)
            {
                return;
            }
            if (mission < 0)
            {
                report("Campaign battles cannot be shared. Pick a Single Mission instead.");
                return;
            }
            if (!RemoteSub.Take())
            {
                report("This mission has no enemy submarine to stand in for your friend. Try The Duel.");
                return;
            }
            // Both games start the player in the same place, so the joining player takes the enemy's.
            if (joined != null)
            {
                RemoteSub.SwapPlaces();
            }
        }

        internal void Update()
        {
            if (hosted != null)
            {
                hosted.Update();
            }
            if (joined != null)
            {
                bool wasConnected = joined.Connected;
                joined.Update();
                if (!wasConnected && joined.Connected)
                {
                    report("Joined " + joined.Peer.Name + "'s session.");
                }
                if (joined.Closed)
                {
                    report(joined.CloseReason);
                    joined = null;
                    Application.runInBackground = wasBackground;
                    steam.LeaveLobby();
                }
            }
            if (simulated != null)
            {
                simulated.Update();
                if (!simulated.Active)
                {
                    simulated = null;
                }
            }
            if (mission != 0 && (PageOpen || BackInMenu()))
            {
                ending.Cancel(); // The player was quicker.
                LeaveMission();
            }
            if (BackInMenu())
            {
                Campaign.CancelLoading();
            }
            Campaign.Update(ending);
            if (ending.Update())
            {
                LeaveMission();
            }
            if (battlePressed)
            {
                battlePressed = PageOpen = false;
                Campaign.StartBattle();
            }
            Exchange();
            Gather();
        }

        private void LeaveMission()
        {
            mission = 0;
            fought = false;
            Campaign.LeaveBattle();
            RemoteSub.Forget();
            SharedWeapons.Forget();
            announcedTo = null; // Tells the friend.
        }

        internal void Draw()
        {
            ending.Draw();
        }

        private void Gather()
        {
            Session friend = Friend;
            lobby.Update(friend, PageOpen);
            if (friend != null && hosted != null && lobby.Mine.Duel.Map == 0 && PageOpen)
            {
                lobby.SetUp(Duels.Default());
                lobby.PickSub(Duels.DefaultSub(true));
            }
            bool start = startPressed && lobby.Start();
            startPressed = false;
            if (start || lobby.TakeStart())
            {
                Load();
            }
        }

        /// <summary>The host's start button. Acted on in Update, because loading changes the menus.</summary>
        internal void StartGame()
        {
            startPressed = true;
        }

        /// <summary>The same for the next battle of the campaign.</summary>
        internal void StartBattle()
        {
            battlePressed = true;
        }

        private void Load()
        {
            LobbyState mine = lobby.Mine;
            if (!Duels.IsKnown(mine.Duel))
            {
                report("Your game does not have the map the host picked.");
                return;
            }
            int friendSub = Friend.PeerLobby.Sub;
            PageOpen = false;
            report("Starting: " + Duels.SubAt(mine.Sub).Name + " against " + Duels.SubAt(friendSub).Name + ", "
                + Duels.Find(mine.Duel).Name + ".");
            Duels.Start(mine.Duel, Duels.SubAt(mine.Sub).Prefab, Duels.SubAt(friendSub).Prefab);
        }

        /// <summary>Moves the friend's sub. Runs with the game's own movement.</summary>
        internal void FixedUpdate()
        {
            RemoteSub.Move(Time.realtimeSinceStartup, Time.deltaTime);
        }

        private void Exchange()
        {
            Session friend = Friend;
            if (friend != announcedTo)
            {
                announcedTo = friend;
                warnedMission = 0;
                if (friend == null)
                {
                    if (fought)
                    {
                        ending.Begin(false, "GAME ENDED", "The connection to your friend is gone.");
                    }
                    SharedWeapons.Follow(new WeaponState[0], 0f); // Nobody steers their torpedoes any more.
                }
                else
                {
                    friend.SendMission(mission);
                    if (mission > 0 && RemoteSub.Vessel == null)
                    {
                        RemoteSub.Take(); // They joined while we were already in a mission.
                    }
                }
            }
            if (friend == null || mission <= 0 || RemoteSub.Player == null)
            {
                return;
            }
            bool together = friend.PeerMission == mission;
            if (!together && friend.PeerMission != 0 && friend.PeerMission != warnedMission)
            {
                warnedMission = friend.PeerMission;
                report(friend.Peer.Name + " is in a different mission. Both of you must pick the same one.");
            }
            fought |= together;
            if (fought && friend.PeerMission == 0)
            {
                ending.Begin(true, "YOU WIN", friend.Peer.Name + " left the battle.");
            }
            Receive(friend, together);
            if (together)
            {
                SendOwn(friend);
            }
        }

        private void Receive(Session friend, bool together)
        {
            float now = Time.realtimeSinceStartup;
            CombatEvent e;
            while (friend.TryNextEvent(out e))
            {
                if (together)
                {
                    Handle(friend, e);
                }
            }
            if (together && friend.PeerStateCount > 0 && RemoteSub.Vessel != null
                && RemoteSub.Follow(friend.PeerState, friend.PeerStateCount, now))
            {
                report(friend.Peer.Name + "'s sub is in your mission.");
            }
            foreach (CombatEvent ended in SharedWeapons.TakeEnded())
            {
                friend.SendEvent(ended);
            }
            SharedWeapons.Follow(together ? friend.PeerWeapons : new WeaponState[0], now);
        }

        private void Handle(Session friend, CombatEvent e)
        {
            switch (e.Kind)
            {
                case Kind.WeaponGone:
                    if (SharedWeapons.EndOwn(e.WeaponId) && e.Hit)
                    {
                        report("Your torpedo hit " + friend.Peer.Name + ".");
                    }
                    break;
                case Kind.Countermeasure:
                    SharedWeapons.PlaceCountermeasure(e);
                    break;
                case Kind.Damage:
                    if (RemoteSub.Damage(e.Damage, e.Sinking))
                    {
                        ending.Begin(true, "YOU WIN", friend.Peer.Name + "'s sub is sinking.");
                    }
                    break;
            }
        }

        private void SendOwn(Session friend)
        {
            float now = Time.realtimeSinceStartup;
            Vessel player = RemoteSub.Player;
            if (now >= nextSend)
            {
                nextSend = now + SendSeconds;
                friend.SendState(RemoteSub.Read(player));
                friend.SendWeapons(SharedWeapons.Read(player,
                    RemoteSub.Vessel == null ? null : RemoteSub.Vessel.transform));
            }
            bool sinkingNow = player.isSinking && !reportedSinking;
            if (now >= nextDamage || sinkingNow)
            {
                nextDamage = now + DamageSeconds;
                DamageSystem system = player.damagesystem;
                float damage = system.shipTotalDamagePoints > 0f
                    ? Mathf.Clamp01(system.shipCurrentDamagePoints / system.shipTotalDamagePoints) : 0f;
                friend.SendEvent(new CombatEvent { Kind = Kind.Damage, Damage = damage, Sinking = player.isSinking });
            }
            if (sinkingNow)
            {
                reportedSinking = true;
                ending.Begin(false, "YOU SUNK", friend.Peer.Name + " wins.");
            }
        }

        /// <summary>Called for every noisemaker and knuckle that appears in this game.</summary>
        internal void CountermeasureMade(Noisemaker made)
        {
            CombatEvent e;
            Session friend = Friend;
            if (friend != null && mission > 0 && friend.PeerMission == mission
                && SharedWeapons.IsOwnCountermeasure(made, RemoteSub.Player, out e))
            {
                friend.SendEvent(e);
            }
        }

        private void Join(ILink link, byte[] key)
        {
            Identity me;
            if (!TryIdentify(out me))
            {
                link.Close();
                return;
            }
            LeaveSession(); // But not the Steam lobby, which is where this link may come from.
            joined = new Session(link, false, key, me, Clock);
            lobby = new Lobby(false);
            lobby.PickSub(Duels.DefaultSub(false));
            Begin();
            report("Connecting to the host");
        }

        private void Begin()
        {
            // Otherwise the game stops, and the connection with it, whenever its window is not in front.
            wasBackground = Application.runInBackground;
            Application.runInBackground = true;
        }

        private bool TryIdentify(out Identity me)
        {
            me = null;
            if (gameData == null)
            {
                report(gameDataError ?? "Still reading the game's data files. Try again in a few seconds.");
                return false;
            }
            me = new Identity(steam.MyName, gameCode, gameData);
            return true;
        }

        private static double Clock()
        {
            return Time.realtimeSinceStartup;
        }

        private static bool BackInMenu()
        {
            // The first page is the main menu. The options page can also open during a mission.
            UIFunctions ui = UIFunctions.globaluifunctions;
            return ui != null && ui.menuSystem != null && ui.menuSystem.Length > 0 && ui.menuSystem[0] != null
                && ui.menuSystem[0].activeInHierarchy;
        }

        /// <summary>A number both games agree on, or NotShared for a mission that cannot be shared.</summary>
        private static int CurrentMission()
        {
            int number = UIFunctions.globaluifunctions.missionmanager.currentMission;
            return GameDataManager.trainingMode ? Training + number
                : GameDataManager.missionMode ? SingleMissions + number
                : NotShared;
        }
    }
}
