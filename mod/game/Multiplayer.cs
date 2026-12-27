using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Threading;
using CWMultiplayer.Net;
using UnityEngine;

namespace CWMultiplayer.Game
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
        private const int CampaignBattles = 5000;
        private const float WarningSeconds = 10f;
        private const int NotShared = -1;

        private readonly Action<string> report;
        private readonly SteamFriends steam;
        private readonly byte[] gameCode = typeof(Vessel).Module.ModuleVersionId.ToByteArray();
        private volatile byte[] gameData;
        private volatile string gameDataError;
        private volatile string installed = "still being read";
        private Modpack[] packs; // Set before gameData.
        private HostedSession hosted;
        private PortOpener opener;
        private byte[] secret;
        private Session joined;
        private SimulatedFriend simulated;
        private Session announcedTo;
        private Lobby lobby = new Lobby(true);
        private bool wasBackground;
        private bool reconnecting;
        private bool startPressed;
        private bool battlePressed;
        private int mission;
        private int warnedMission;
        private float nextWarning;
        private float nextSend;
        private float nextDamage;
        private bool sendEnemies;
        private bool reportedSinking;
        private bool fought; // Both players have been in this battle together.
        private BattleSettings battle;  // The one from the lobby that is loading or being fought.
        private bool ours;              // The mission is that battle, and not one from the game's own menus.
        private bool withFriend;        // It is a campaign battle with a sub for the friend.
        private bool leads;             // This player is the host, or alone, and keeps the campaign.
        private bool joinedHost;
        private bool friendGone;
        private bool aimsAtFriend;
        private bool won;
        private bool lost;
        private int lastTogether;       // The last campaign battle that was started with a friend.
        private BattleSettings duel;    // Kept while the lobby is set to a campaign.
        private readonly MatchEnd ending = new MatchEnd();

        internal readonly Campaign Campaign;

        internal Multiplayer(Action<string> report, SteamFriends steam, Campaign campaign)
        {
            Campaign = campaign;
            this.report = report;
            this.steam = steam;
            steam.FriendArrived = link => { if (hosted != null) { hosted.Add(link); } else { link.Close(); } };
            steam.InviteAccepted = Join;
            string assets = Application.streamingAssetsPath;
            Thread reader = new Thread(() =>
            {
                try
                {
                    byte[] hash = GameFiles.Hash(assets, out packs);
                    installed = string.Join(", ", Array.ConvertAll(packs, pack => pack.ToString()));
                    gameData = hash; // Last, because it says that the rest is ready.
                }
                catch (Exception e)
                {
                    gameDataError = "Could not read the game's data files: " + e.Message;
                }
            });
            reader.IsBackground = true;
            reader.Start();
        }

        /// <summary>What this game has installed, for the player to compare. </summary>
        internal string Installed { get { return installed; } }

        internal bool Hosting { get { return hosted != null; } }

        internal bool Joining { get { return joined != null; } }

        internal bool Simulating { get { return simulated != null; } }

        /// <summary>The simulated friend's sub, which the host picks for it.</summary>
        internal void PickSimulatedSub(int sub)
        {
            simulated.Sub = sub;
        }

        /// <summary>For the host: the lobby prepares the next battle of the campaign instead of a duel.</summary>
        internal bool CampaignMode { get; set; }

        /// <summary>The menu should open the campaign's page by itself, because one of its battles is over.</summary>
        internal bool ComeBack { get; set; }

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
            Func<ILink> dial = () => new TcpLink(parsed.Address, parsed.Port);
            Join(dial(), parsed.Secret, dial);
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
                    () => SharedWeapons.ArsenalOf(RemoteSub.Body));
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
            ours = Duels.Loading != 0;
            withFriend &= ours;
            Duels.Loaded();
            warnedMission = 0;
            announcedTo = null;
            reportedSinking = fought = joinedHost = friendGone = won = lost = false;
            ending.Cancel();
            RemoteSub.Forget();
            EnemySubs.Forget();
            SharedWeapons.Forget();
            MapMarkers.Forget();
            if (InCampaign)
            {
                mission = withFriend ? CampaignBattles + battle.Battle : NotShared;
                lastTogether = withFriend ? battle.Battle : 0;
                ComeBack = leads;
                EnemySubs.Take(battle.Enemies.Length, leads);
                if (withFriend)
                {
                    RemoteSub.TakeComrade(GameDataManager.enemyvesselsonlevel[battle.Enemies.Length]);
                }
                return;
            }
            mission = ours ? CustomDuels + battle.Map : CurrentMission();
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
            bool dropped = Friend != null && Friend.Reconnecting;
            if (dropped != reconnecting)
            {
                reconnecting = dropped;
                if (dropped || Friend != null)
                {
                    report(dropped ? "The connection to " + Friend.Peer.Name + " is lost. Reconnecting."
                        : "Connected to " + Friend.Peer.Name + " again.");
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
            if (Duels.Loading != 0 && BackInMenu())
            {
                CancelLoading(); // The player went back before the battle began.
            }
            if (InCampaign && mission != 0)
            {
                Judge();
                bool wasAimed = aimsAtFriend;
                aimsAtFriend = withFriend && Friend != null && RemoteSub.MarkComrade();
                if (aimsAtFriend && !wasAimed)
                {
                    Log.Info("the player's target is the friend");
                }
                CombatEvent marker;
                if (SharesMap && MapMarkers.TryPlace(out marker))
                {
                    Friend.SendEvent(marker);
                    Log.Info("you marked the map: " + marker.Idea + ", enemy " + marker.Enemy);
                }
            }
            if (ending.Update())
            {
                LeaveMission();
            }
            if (battlePressed)
            {
                battlePressed = PageOpen = false;
                Load(Campaign.NextBattle(), Campaign.Sub, -1);
            }
            try
            {
                Exchange();
            }
            catch (Exception e)
            {
                CloseAfter(e);
            }
            Gather();
        }

        private void LeaveMission()
        {
            aimsAtFriend = false;
            mission = 0;
            fought = false;
            Difficulty.GiveBack();
            RemoteSub.Forget();
            EnemySubs.Forget();
            SharedWeapons.Forget();
            MapMarkers.Forget();
            announcedTo = null; // Tells the friend.
        }

        internal void Draw()
        {
            if (InCampaign && mission != 0 && EnemySubs.Any && RemoteSub.Player != null && !ending.Active)
            {
                GUI.Box(new Rect(10f, 40f, 460f, 26f), Situation());
                if (aimsAtFriend && Friend != null)
                {
                    GUI.Box(new Rect(10f, 70f, 460f, 42f), "Your target is " + Friend.Peer.Name + ", who is on your side.\n"
                        + "Your weapons cannot hit them. Find an enemy.");
                }
                if (SharesMap)
                {
                    MapMarkers.Draw(Friend.Peer.Name, aimsAtFriend ? 116f : 70f);
                }
            }
            ending.Draw();
            if (Friend != null && Friend.Reconnecting)
            {
                GUI.Box(new Rect((Screen.width - 460f) / 2f, 120f, 460f, 42f), "The connection to " + Friend.Peer.Name
                    + " is lost.\nReconnecting, " + Friend.SecondsLeft + " seconds left.");
            }
        }

        /// <summary>Whether both players are fighting this campaign battle now, and can mark each other's maps.</summary>
        private bool SharesMap
        {
            get
            {
                return withFriend && mission > 0 && !friendGone && RemoteSub.Player != null && Friend != null
                    && Friend.PeerMission == mission;
            }
        }

        private bool InCampaign { get { return ours && !battle.IsDuel; } }

        /// <summary>For the line on the screen during a campaign battle.</summary>
        private string Situation()
        {
            string text = "Enemies left: " + EnemySubs.Left;
            Vessel friend = RemoteSub.Vessel;
            if (friend == null || Friend == null)
            {
                return text;
            }
            Vector3 way = friend.transform.position - RemoteSub.Player.transform.position;
            float bearing = (Mathf.Atan2(way.x, way.z) * Mathf.Rad2Deg + 360f) % 360f;
            return text + "     " + Friend.Peer.Name + ": bearing " + bearing.ToString("000") + ", "
                + (way.magnitude * GameDataManager.yardsScale).ToString("0") + " yards, damage "
                + (100f * RemoteSub.DamageOf(friend)).ToString("0") + "%";
        }

        /// <summary>Watches a campaign battle, and says so when it is decided.</summary>
        private void Judge()
        {
            Vessel player = RemoteSub.Player;
            if (player == null)
            {
                return;
            }
            Session friend = Friend;
            bool friendFights = withFriend && !friendGone && friend != null && fought && RemoteSub.Vessel != null;
            if (!won && EnemySubs.AllSunk && (!player.isSinking || friendFights))
            {
                won = true;
                if (leads)
                {
                    Campaign.Won(battle.Battle);
                }
                else if (friend != null)
                {
                    friend.SendBattleWon(battle.Battle);
                }
                bool last = battle.Battle == battle.Battles;
                ending.Begin(true, last ? "CAMPAIGN WON" : "YOU WIN",
                    last ? "Every enemy of the campaign is sunk." : "Battle " + battle.Battle + " of " + battle.Battles
                    + ": all enemies are sunk.");
            }
            else if (!won && !lost && player.isSinking)
            {
                lost = true;
                if (leads)
                {
                    Campaign.Lost(battle.Battle, friendFights ? friend.Peer.Name : null);
                }
                ending.Begin(false, "YOU SUNK", friendFights ? friend.Peer.Name + " fights on."
                    : "Battle " + battle.Battle + " of " + battle.Battles + " is lost. You can try it again.");
            }
        }

        private void Gather()
        {
            Session friend = Friend;
            lobby.Update(friend, PageOpen);
            if (friend != null && hosted != null)
            {
                TakeResult(friend);
                if (PageOpen)
                {
                    Prepare();
                }
            }
            bool accepted;
            if (friend != null && friend.TryTakeAnswer(out accepted))
            {
                report(friend.Peer.Name + (accepted ? " accepted your suggestion." : " declined your suggestion."));
            }
            bool start = startPressed && lobby.Start();
            startPressed = false;
            if (start || lobby.TakeStart())
            {
                Load(lobby.Mine.Battle, lobby.Mine.Sub, Friend.PeerLobby.Sub);
            }
        }

        /// <summary>A sunk host learns here that the friend won the battle without them.</summary>
        private void TakeResult(Session friend)
        {
            int number = friend.TakeBattleWon();
            if (number != 0 && number == lastTogether && Campaign.Won(number))
            {
                report(friend.Peer.Name + " sank the last enemy. Battle " + number + " is won.");
            }
        }

        /// <summary>For the host: puts the duel or the campaign's next battle in the lobby.</summary>
        private void Prepare()
        {
            BattleSettings offered = lobby.Mine.Battle;
            if (CampaignMode)
            {
                if (offered.IsDuel && offered.Map != 0)
                {
                    duel = offered;
                }
                lobby.SetUp(Campaign.NextBattle());
                lobby.PickSub(Campaign.Sub);
            }
            else if (!offered.IsDuel || offered.Map == 0)
            {
                duel = duel.Map == 0 ? Duels.Default() : duel;
                lobby.SetUp(duel);
                if (offered.IsDuel) // A new session. Otherwise the sub from the campaign stays.
                {
                    lobby.PickSub(Duels.DefaultSub(true));
                }
            }
        }

        /// <summary>For the host: what the guest would like to play instead, if there is such a wish.</summary>
        internal bool TryGetSuggestion(out BattleSettings wanted)
        {
            Suggestion suggestion = Friend.PeerSuggestion;
            wanted = suggestion.In(lobby.Mine.Battle);
            return Hosting && suggestion.Map != 0 && lobby.Mine.Battle.Map != 0 && Duels.IsKnown(wanted);
        }

        internal void Answer(bool accept)
        {
            BattleSettings wanted;
            accept &= TryGetSuggestion(out wanted);
            if (accept && CampaignMode)
            {
                Campaign.Change(Suggestion.From(wanted));
            }
            else if (accept)
            {
                lobby.SetUp(wanted);
            }
            Friend.AnswerSuggestion(accept);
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

        /// <param name="friendSub">Place in the list of subs, or -1 to fight alone.</param>
        private void Load(BattleSettings chosen, int mySub, int friendSub)
        {
            if (!Duels.IsKnown(chosen))
            {
                report("Your game does not have the map or the subs of this battle.");
                return;
            }
            PageOpen = false;
            battle = chosen;
            leads = joined == null;
            withFriend = !chosen.IsDuel && friendSub >= 0;
            List<string> others = new List<string>();
            foreach (byte enemy in chosen.Enemies ?? new byte[0])
            {
                others.Add(Duels.Subs[enemy].Prefab);
            }
            if (friendSub >= 0)
            {
                others.Add(Duels.SubAt(friendSub).Prefab); // The last one, where MissionLoaded looks for it.
            }
            string place = ", " + Duels.Find(chosen).Name + ".";
            report(chosen.IsDuel
                ? "Starting: " + Duels.SubAt(mySub).Name + " against " + Duels.SubAt(friendSub).Name + place
                : "Battle " + chosen.Battle + " of " + chosen.Battles + ": " + Campaign.Count(chosen.Enemies.Length)
                    + ", " + Difficulty.Names[chosen.Difficulty] + place);
            try
            {
                if (!chosen.IsDuel)
                {
                    Difficulty.Use(chosen.Difficulty);
                }
                Duels.Start(chosen, Duels.SubAt(mySub).Prefab, others.ToArray());
            }
            catch (Exception e)
            {
                Log.Error("could not start the battle: " + e);
                report("The battle could not be started.");
                CancelLoading();
            }
        }

        private static void CancelLoading()
        {
            Duels.Loaded();
            Difficulty.GiveBack();
        }

        /// <summary>Moves the subs that the friend's game commands. Runs with the game's own movement.</summary>
        internal void FixedUpdate()
        {
            try
            {
                RemoteSub.Move(Time.realtimeSinceStartup, Time.deltaTime);
                EnemySubs.Move(Time.realtimeSinceStartup, Time.deltaTime);
            }
            catch (Exception e)
            {
                CloseAfter(e);
            }
        }

        /// <summary>What the friend sent has led to an error, which would happen again in the next frame.</summary>
        private void CloseAfter(Exception problem)
        {
            Log.Error("the session caused an error: " + problem);
            RemoteSub.Forget();
            Leave(); // Before the enemies, because they may be what is broken.
            report("The session was closed because of an error.");
            EnemySubs.TakeAll();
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
                    if (fought && !withFriend)
                    {
                        ending.Begin(false, "GAME ENDED", "The connection to your friend is gone.");
                    }
                    SharedWeapons.Follow(new WeaponState[0], 0f); // Nobody steers their torpedoes any more.
                }
                else
                {
                    friend.SendMission(mission);
                    if (mission > 0 && !withFriend && RemoteSub.Vessel == null)
                    {
                        RemoteSub.Take(); // They joined while we were already in a mission.
                    }
                }
            }
            if (withFriend && mission > 0 && !friendGone && (friend == null || fought && friend.PeerMission == 0))
            {
                friendGone = true;
                EnemySubs.TakeAll();
                RemoteSub.SendAway();
                report("You fight on alone.");
            }
            if (friend == null || mission <= 0 || RemoteSub.Player == null)
            {
                return;
            }
            bool together = friend.PeerMission == mission;
            if (!together && friend.PeerMission != 0 && friend.PeerMission != warnedMission
                && Time.realtimeSinceStartup >= nextWarning)
            {
                nextWarning = Time.realtimeSinceStartup + WarningSeconds;
                warnedMission = friend.PeerMission;
                report(friend.Peer.Name + " is in a different mission. Both of you must pick the same one.");
            }
            fought |= together;
            if (fought && friend.PeerMission == 0 && !withFriend)
            {
                ending.Begin(true, "YOU WIN", friend.Peer.Name + " left the battle.");
            }
            Receive(friend, together && !friendGone);
            if (together && !friendGone)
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
            if (together && withFriend)
            {
                if (!leads && !joinedHost && friend.PeerStateCount > 0)
                {
                    joinedHost = true;
                    RemoteSub.JoinHost(friend.PeerState);
                }
                if (EnemySubs.Follow(friend.PeerEnemies, friend.PeerEnemiesCount, now, leads) > 0)
                {
                    report("An enemy is sinking. Enemies left: " + EnemySubs.Left + ".");
                }
            }
            foreach (CombatEvent ended in SharedWeapons.TakeEnded())
            {
                friend.SendEvent(ended);
            }
            if (!friend.Reconnecting) // Until then their weapons wait where they were last seen.
            {
                SharedWeapons.Follow(together ? friend.PeerWeapons : new WeaponState[0], now);
            }
        }

        private void Handle(Session friend, CombatEvent e)
        {
            switch (e.Kind)
            {
                case Kind.WeaponGone:
                    bool byEnemy;
                    string what;
                    if (SharedWeapons.EndOwn(e.WeaponId, e.Hit, out byEnemy, out what) && e.Hit)
                    {
                        report(byEnemy ? "A " + what + " hit " + friend.Peer.Name + "."
                            : "Your " + what + " hit " + (withFriend ? "an enemy." : friend.Peer.Name + "."));
                    }
                    break;
                case Kind.Countermeasure:
                    SharedWeapons.PlaceCountermeasure(e);
                    break;
                case Kind.Marker:
                    if (withFriend && MapMarkers.Receive(e))
                    {
                        Log.Info("friend marked the map: " + e.Idea + ", enemy " + e.Enemy);
                    }
                    break;
                case Kind.Damage:
                    if (!RemoteSub.Damage(e.Damage, e.Sinking))
                    {
                        break;
                    }
                    if (withFriend)
                    {
                        report(friend.Peer.Name + "'s sub is sinking. You fight on alone.");
                    }
                    else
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
                sendEnemies = !sendEnemies; // Every other time, because they are the largest message.
                if (withFriend && sendEnemies)
                {
                    if (leads && friend.PeerStateCount > 0)
                    {
                        EnemySubs.Divide(now, simulated == null);
                    }
                    friend.SendEnemies(EnemySubs.Read(leads));
                }
            }
            bool sinkingNow = player.isSinking && !reportedSinking;
            if (now >= nextDamage || sinkingNow)
            {
                nextDamage = now + DamageSeconds;
                friend.SendEvent(new CombatEvent
                {
                    Kind = Kind.Damage, Damage = RemoteSub.DamageOf(player), Sinking = player.isSinking,
                });
            }
            if (sinkingNow)
            {
                reportedSinking = true;
                if (!withFriend)
                {
                    ending.Begin(false, "YOU SUNK", friend.Peer.Name + " wins.");
                }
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

        private void Join(ILink link, byte[] key, Func<ILink> redial)
        {
            Identity me;
            if (!TryIdentify(out me))
            {
                link.Close();
                return;
            }
            LeaveSession(); // But not the Steam lobby, which is where this link may come from.
            joined = new Session(link, false, key, me, Clock, redial);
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
            Log.Info("Modpacks: " + installed);
            me = new Identity(steam.MyName, gameCode, gameData, packs);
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
