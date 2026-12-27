using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using CWMultiplayer.Net;

/// <summary>Checks the network code outside the game. Run with tests/run.sh.</summary>
internal static class NetTests
{
    private static readonly byte[] Secret = { 1, 2, 3, 4, 5, 6, 7, 8 };
    private static double now;
    private static readonly List<string> Log = new List<string>();

    private static Identity Player(string name, byte code = 1, byte data = 2)
    {
        byte[] a = new byte[16], b = new byte[32];
        a[0] = code;
        b[0] = data;
        return new Identity(name, a, b, new[] { Pack("Cold Waters itself", "", 1), Pack("DotMod", "v0.4c", data) });
    }

    private static Modpack Pack(string name, string detail, byte hash)
    {
        byte[] bytes = new byte[Modpack.HashSize];
        bytes[0] = hash;
        return new Modpack { Name = name, Detail = detail, Hash = bytes };
    }

    private static int Main()
    {
        int failed = 0;
        foreach (Action test in new Action[]
        {
            JoinCodes, TwoPlayers, SimulatedFriendSails, SimulatedFriendFights, SimulatedMissiles, Weapons, BadCombat, LobbyStarts, LobbyRefuses, Suggestions, MarkedMaps, Modpacks, Refusals, Reconnects, ReconnectsThroughSteam, ReconnectTooLate, ReconnectImpostor, ReconnectFlood, SilentVisitors, ConnectionFlood, HostileFriend, Hidden, BadSizes, BadPlayerAfterJoining,
            BadPositions, GuestChecksHost, Flood, StalledReader, FreezeIsForgiven, Garbage, GarbageOnTheWire, Names,
            Campaigns, EnemyReports, HostWinsAlone, SimulatedFriendHelps, FileHash, RouterOpens, RouterProblems, SlowRouterAnswer, PublicAddresses,
        })
        {
            Log.Clear();
            now = 0;
            try
            {
                test();
                Console.WriteLine("ok      " + test.Method.Name);
            }
            catch (Exception e)
            {
                failed++;
                Console.WriteLine("FAILED  " + test.Method.Name + ": " + e);
            }
        }
        Console.WriteLine(failed == 0 ? "ALL OK" : failed + " FAILED");
        return failed;
    }

    private static void Check(bool condition, string what)
    {
        if (!condition)
        {
            throw new Exception(what + " | log: " + string.Join(" / ", Log.ToArray()));
        }
    }

    private static HostedSession Host()
    {
        return new HostedSession(0, Secret, Player("Frank"), () => now, Log.Add);
    }

    private static Session Guest(HostedSession host, byte[] secret = null, Identity me = null)
    {
        return new Session(new TcpLink(IPAddress.Loopback, host.Port), false, secret ?? Secret,
            me ?? Player("Friend"), () => now, null);
    }

    private static bool Until(Func<bool> done, params Action[] steps)
    {
        for (int i = 0; i < 1500; i++)
        {
            foreach (Action step in steps)
            {
                step();
            }
            if (done())
            {
                return true;
            }
            Thread.Sleep(1);
        }
        return false;
    }

    private static Session Joined(HostedSession host)
    {
        Session guest = Guest(host);
        Check(Until(() => guest.Connected && host.Guest != null, host.Update, guest.Update), "should connect");
        return guest;
    }

    private static SubState Somewhere()
    {
        return new SubState { TimeMs = 5, X = 10.5f, Y = 998f, Z = -20.25f, Heading = 218f, Speed = 1f, Telegraph = 3 };
    }

    private static void JoinCodes()
    {
        JoinCode code = new JoinCode(IPAddress.Parse("203.0.113.77"), 27541, Secret);
        string text = code.ToString();
        Check(text.Length == 29, text);
        JoinCode read;
        Check(JoinCode.TryParse("  " + text.ToLower().Replace("-", " ") + "\n", out read), "should parse");
        Check(read.Address.Equals(code.Address) && read.Port == 27541 && Wire.SameBytes(read.Secret, Secret), "same content");
        foreach (string nobody in new[] { "0.0.0.0", "224.0.0.1", "255.255.255.255" })
        {
            Check(!JoinCode.TryParse(new JoinCode(IPAddress.Parse(nobody), 80, Secret).ToString(), out read), nobody);
        }
        int accepted = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char other = text[i] == '7' ? '8' : '7';
            accepted += JoinCode.TryParse(text.Substring(0, i) + other + text.Substring(i + 1), out read) ? 1 : 0;
        }
        Check(accepted <= 1, "typing mistakes accepted: " + accepted);
        foreach (string bad in new[] { null, "", "ABCD", text + "A", text.Replace('-', '/'), new string('A', 100000), "\u0130" })
        {
            Check(!JoinCode.TryParse(bad, out read), "accepted " + bad);
        }
    }

    private static void TwoPlayers()
    {
        HostedSession host = Host();
        Session guest = Joined(host);
        Check(guest.Peer.Name == "Frank" && host.Guest.Peer.Name == "Friend", "names");
        guest.SendState(Somewhere());
        guest.SendMission(6);
        guest.SendState(Somewhere());
        host.Guest.SendMission(6);
        Check(Until(() => host.Guest.PeerStateCount == 1 && guest.PeerMission == 6, host.Update, guest.Update), "state");
        SubState got = host.Guest.PeerState;
        Check(got.X == 10.5f && got.Y == 998f && got.Z == -20.25f && got.Heading == 218f && got.Telegraph == 3, "values");
        guest.Leave();
        Check(Until(() => host.Guest == null, host.Update), "leaving");
        Check(Log.Contains("Friend left the session."), "said why");
        Joined(host);
        host.Stop();
    }

    private static void SimulatedFriendSails()
    {
        HostedSession host = Host();
        SimulatedFriend friend = new SimulatedFriend(host.Port, Secret, Player("Frank"), () => now,
            () => Carries(-1, -1));
        Check(Until(() => host.Guest != null, host.Update, friend.Update), "should join");
        host.Guest.SendMission(6);
        host.Guest.SendState(Somewhere());
        List<SubState> track = new List<SubState>();
        int seen = 0;
        Until(() => now >= 100, () => now += 0.1, friend.Update, host.Update, () =>
        {
            if (host.Guest.PeerStateCount > seen)
            {
                seen = host.Guest.PeerStateCount;
                track.Add(host.Guest.PeerState);
            }
        });
        Check(track.Count >= 400, "positions: " + track.Count);
        SubState first = track[0], last = track[track.Count - 1];
        double apart = Math.Sqrt(Math.Pow(first.X - 10.5, 2) + Math.Pow(first.Z + 20.25, 2));
        Check(Math.Abs(apart - 40) < 1, "starts " + apart + " away");
        Check(Math.Abs(last.X - first.X) + Math.Abs(last.Z - first.Z) > 3, "moves");
        Check(last.Speed > 1.2f, "changes speed: " + last.Speed);
        for (int i = 1; i < track.Count; i++)
        {
            Check(Math.Abs(track[i].X - track[i - 1].X) < 0.1f, "no jumps");
        }
        friend.Stop();
        Check(Until(() => host.Guest == null, host.Update), "leaves");
        host.Stop();
    }

    private static Arsenal Carries(int torpedo, int noisemaker, int missile = -1, int dropped = -1)
    {
        return new Arsenal { Torpedo = torpedo, Noisemaker = noisemaker, Missile = missile, Dropped = dropped };
    }

    /// <summary>One that drops a torpedo near us, and then one that dives at our sub at the surface.</summary>
    private static void SimulatedMissiles()
    {
        foreach (int dropped in new[] { 9, -1 })
        {
            HostedSession host = Host();
            SimulatedFriend friend = new SimulatedFriend(host.Port, Secret, Player("Frank"), () => now,
                () => Carries(-1, -1, 4, dropped));
            Check(Until(() => host.Guest != null, host.Update, friend.Update), "should join");
            SubState me = Somewhere();
            me.Y = dropped < 0 ? 999.95f : 995f;
            host.Guest.SendMission(6);
            double highest = 0, fastest = 0, last = 0, nearest = 1000;
            bool torpedo = false;
            for (int i = 0; i < 1400 && !torpedo; i++)
            {
                now += 0.1;
                host.Guest.SendState(me);
                friend.Update();
                host.Update();
                foreach (WeaponState weapon in host.Guest.PeerWeapons)
                {
                    double distance = Math.Sqrt(Math.Pow(weapon.X - me.X, 2) + Math.Pow(weapon.Z - me.Z, 2));
                    if (weapon.Type == 9)
                    {
                        torpedo = true;
                        Check(distance < 8 && weapon.Y < 1000 && weapon.Y > 999.9, "drops it near us, at " + distance);
                        continue;
                    }
                    Check(weapon.Type == 4, "missile type");
                    Check((weapon.Flags & WeaponFlags.Searching) == 0 || dropped < 0, "only the other kind searches");
                    highest = Math.Max(highest, weapon.Y);
                    fastest = Math.Max(fastest, weapon.Speed);
                    nearest = Math.Min(nearest, Math.Sqrt(distance * distance + Math.Pow(weapon.Y - 1000, 2)));
                    last = now;
                }
            }
            Check(highest > 1001 && highest < 1004 && fastest > 2, "it flies, height " + highest + " speed " + fastest);
            Check(torpedo == (dropped >= 0), "torpedo");
            Check(torpedo || nearest < 0.7, "it reaches us, was " + nearest);
            Check(torpedo || now - last > 5 && host.Guest.PeerWeapons.Length == 0, "it is gone afterwards");
            friend.Stop();
            host.Stop();
        }
    }

    private static void SimulatedFriendFights()
    {
        HostedSession host = Host();
        SimulatedFriend friend = new SimulatedFriend(host.Port, Secret, Player("Frank"), () => now, () => Carries(7, 2));
        Check(Until(() => host.Guest != null, host.Update, friend.Update), "should join");
        SubState me = Somewhere();
        WeaponState shot = new WeaponState { Id = 1, Type = 5, Flags = WeaponFlags.Searching, Speed = 0.4f };
        host.Guest.SendMission(6);
        host.Guest.SendState(me);
        bool torpedoSeen = false, warned = false, struck = false, noisemaker = false, sunk = false;
        int hits = 0;
        // It fires at us; we let its torpedo arrive. Then we put two of ours on top of it.
        Action[] steps = { () => now += 0.1, friend.Update, host.Update, () =>
        {
            Session peer = host.Guest;
            peer.SendState(me);
            foreach (WeaponState weapon in peer.PeerWeapons)
            {
                Check(weapon.Type == 7, "torpedo type");
                torpedoSeen = true;
                warned |= (weapon.Flags & WeaponFlags.Homing) != 0;
                double distance = Math.Sqrt(Math.Pow(weapon.X - me.X, 2) + Math.Pow(weapon.Z - me.Z, 2));
                if (distance < 0.5 && !struck)
                {
                    struck = true;
                    peer.SendEvent(new CombatEvent { Kind = Kind.WeaponGone, WeaponId = weapon.Id, Hit = true });
                }
            }
            CombatEvent e;
            while (peer.TryNextEvent(out e))
            {
                noisemaker |= e.Kind == Kind.Countermeasure && e.Type == 2;
                sunk |= e.Kind == Kind.Damage && e.Sinking;
                if (e.Kind == Kind.WeaponGone)
                {
                    Check(e.Hit && e.WeaponId == shot.Id, "hit by the right weapon");
                    hits++;
                    shot.Id++;
                }
            }
            if (struck && peer.PeerStateCount > 0)
            {
                shot.X = peer.PeerState.X + (noisemaker ? 0 : 5);
                shot.Y = peer.PeerState.Y;
                shot.Z = peer.PeerState.Z;
                peer.SendWeapons(new[] { shot });
            }
        } };
        for (int i = 0; i < 4 && !sunk; i++)
        {
            Until(() => sunk, steps);
        }
        Check(torpedoSeen && warned && struck, "its torpedo reaches us: " + torpedoSeen + warned + struck);
        Check(noisemaker, "it drops a noisemaker");
        Check(sunk && hits == 2, "two hits sink it, was " + hits);
        host.Guest.SendMission(6);
        host.Guest.SendState(me);
        CombatEvent afresh = new CombatEvent();
        Check(Until(() => host.Guest.TryNextEvent(out afresh) && afresh.Kind == Kind.Damage && !afresh.Sinking,
            () => now += 0.1, friend.Update, host.Update), "a new round starts with a sound sub");
        host.Stop();
    }

    private static void Weapons()
    {
        HostedSession host = Host();
        Session guest = Joined(host);
        WeaponState[] many = new WeaponState[WeaponState.MaxPerMessage];
        for (int i = 0; i < many.Length; i++)
        {
            many[i] = new WeaponState { Id = (ushort)i, Type = 3, X = i, Y = 999f, Heading = 90f, Speed = 0.4f,
                Flags = WeaponFlags.Homing };
        }
        guest.SendMission(6);
        guest.SendWeapons(many);
        guest.SendEvent(new CombatEvent { Kind = Kind.Damage, Damage = 0.5f });
        Check(Until(() => host.Guest.PeerWeapons.Length == many.Length, host.Update), "a full message fits");
        WeaponState got = host.Guest.PeerWeapons[11];
        Check(got.Id == 11 && got.X == 11f && got.Heading == 90f && got.Flags == WeaponFlags.Homing, "values");
        CombatEvent e;
        Check(Until(() => host.Guest.TryNextEvent(out e), host.Update), "event");
        guest.SendWeapons(new WeaponState[0]);
        Check(Until(() => host.Guest.PeerWeapons.Length == 0, host.Update), "all gone");
        for (int i = 0; i < 250; i++)
        {
            guest.SendEvent(new CombatEvent { Kind = Kind.Damage });
        }
        Check(Until(() => host.Guest == null, host.Update) && Log.Exists(l => l.Contains("too many events")), "bounded");
        host.Stop();
    }

    private static void LobbyStarts()
    {
        HostedSession host = Host();
        Session guest = Joined(host);
        Lobby a = new Lobby(true), b = new Lobby(false);
        Action both = () => { host.Update(); guest.Update(); a.Update(host.Guest, true); b.Update(guest, true); };
        b.SetReady(true);
        Check(!b.Mine.Ready, "nothing to be ready for");
        BattleSettings duel = new BattleSettings { Map = 2, Time = 1, Weather = 3, Sea = 4, Layer = 5, Seed = -7 };
        a.SetUp(duel);
        a.PickSub(200);
        Check(Until(() => b.Mine.Battle.Same(duel) && guest.PeerLobby.Sub == 200, both), "guest sees the choice");
        Check(!a.CanStart && !a.Start(), "guest is not ready");
        b.PickSub(1);
        b.SetReady(true);
        Check(Until(() => a.CanStart, both) && host.Guest.PeerLobby.Sub == 1, "guest is ready");
        duel.Weather = 0;
        a.SetUp(duel);
        Check(!a.CanStart, "ready for other weather");
        Check(Until(() => b.Mine.Battle.Same(duel), both) && !b.Mine.Ready && b.Mine.Sub == 1, "has to agree again");
        b.SetUp(new BattleSettings { Map = 9 });
        Check(b.Mine.Battle.Same(duel), "a guest cannot change the duel");
        b.SetReady(true);
        Check(Until(() => a.CanStart, both), "ready again");
        a.PickSub(3);
        Check(a.Start(), "start");
        Check(Until(() => b.TakeStart(), both), "guest starts");
        Check(guest.PeerLobby.Sub == 3, "with the host's last choice");
        Check(!b.TakeStart(), "only once");
        host.Stop();

        // The simulated friend gets ready by itself, and not while a mission runs.
        host = Host();
        SimulatedFriend friend = new SimulatedFriend(host.Port, Secret, Player("Frank"), () => now, () => Carries(-1, -1));
        a = new Lobby(true);
        a.SetUp(duel);
        friend.Sub = 6;
        Check(Until(() => a.CanStart, () => now += 0.1, host.Update, friend.Update, () => a.Update(host.Guest, true)),
            "simulated friend is ready");
        Check(host.Guest.PeerLobby.Sub == 6, "with the sub it was given");
        host.Guest.SendMission(6);
        Check(Until(() => !a.CanStart, host.Update, friend.Update, () => a.Update(host.Guest, true)), "busy");
        host.Stop();
    }

    private static void Suggestions()
    {
        HostedSession host = Host();
        Session guest = Joined(host);
        Lobby a = new Lobby(true), b = new Lobby(false);
        Action both = () => { host.Update(); guest.Update(); a.Update(host.Guest, true); b.Update(guest, true); };
        BattleSettings battle = new BattleSettings { Map = 2, Time = 1, Seed = 9, Battle = 1, Battles = 2, Enemies = new byte[] { 4 } };
        a.SetUp(battle);
        Check(Until(() => b.Mine.Battle.Same(battle), both), "guest sees the battle");
        b.SetReady(true);
        Check(Until(() => a.CanStart, both), "ready");
        b.PickSub(3);
        Check(!b.Mine.Ready, "another sub has to be agreed to");
        Check(Until(() => host.Guest.PeerLobby.Sub == 3 && !a.CanStart, both), "host sees the guest's sub");

        Suggestion wish = new Suggestion { Map = 7, Time = 3, Weather = 2, Sea = 1, Layer = 4 };
        guest.SendSuggestion(wish);
        Check(Until(() => host.Guest.PeerSuggestion.Map != 0, both), "host sees the wish");
        Check(host.Guest.PeerSuggestion.Equals(wish) && a.Mine.Battle.Same(battle), "and nothing changes by itself");
        BattleSettings wanted = host.Guest.PeerSuggestion.In(battle);
        Check(wanted.Map == 7 && wanted.Layer == 4 && wanted.Seed == 9 && wanted.Enemies[0] == 4, "only map and conditions");
        a.SetUp(wanted);
        host.Guest.AnswerSuggestion(true);
        bool accepted = false;
        Check(Until(() => guest.TryTakeAnswer(out accepted), both) && accepted, "accepted");
        Check(Until(() => b.Mine.Battle.Same(wanted), both), "guest sees the new battle");
        Check(guest.MySuggestion.Map == 0 && host.Guest.PeerSuggestion.Map == 0, "settled");
        host.Guest.AnswerSuggestion(true); // To nothing.
        guest.SendMission(1);
        Check(Until(() => host.Guest.PeerMission == 1, both) && !guest.TryTakeAnswer(out accepted), "no answer without a wish");
        guest.SendSuggestion(wish);
        Check(Until(() => host.Guest.PeerSuggestion.Map != 0, both), "again");
        host.Guest.AnswerSuggestion(false);
        Check(Until(() => guest.TryTakeAnswer(out accepted), both) && !accepted, "declined");
        host.Guest.SendSuggestion(wish);
        Check(Until(() => guest.Closed, both), "a host does not suggest");
        host.Stop();

        host = Host();
        guest = Joined(host);
        guest.AnswerSuggestion(true);
        Check(Until(() => host.Guest == null, host.Update, guest.Update), "a guest does not answer");
        host.Stop();
        Refused(() => Suggestion.Unpack(new byte[Suggestion.Size]));
        Refused(() => Suggestion.Unpack(new byte[] { 1, 0, 0, 0, 0 }));
    }

    private static void MarkedMaps()
    {
        CombatEvent good = new CombatEvent { Kind = Kind.Marker, Idea = Idea.WatchOut, Enemy = 8, X = -12.5f, Z = 4000f };
        Check(CombatEvent.Unpack(Kind.Marker, good.Pack()).Equals(good), "arrives as it was sent");
        Refused(() => CombatEvent.Unpack(Kind.Marker, new CombatEvent { Kind = Kind.Marker, Idea = (Idea)3 }.Pack()));
        Refused(() => CombatEvent.Unpack(Kind.Marker, new CombatEvent { Kind = Kind.Marker, Enemy = 9 }.Pack()));
        foreach (float bad in new[] { float.NaN, float.PositiveInfinity, 5001f, -1e30f })
        {
            Refused(() => CombatEvent.Unpack(Kind.Marker, new CombatEvent { Kind = Kind.Marker, X = bad }.Pack()));
            Refused(() => CombatEvent.Unpack(Kind.Marker, new CombatEvent { Kind = Kind.Marker, Z = bad }.Pack()));
        }
        Refused(() => CombatEvent.Unpack(Kind.Marker, new byte[9]));
    }

    private static void LobbyRefuses()
    {
        // A start the guest has not agreed to does nothing, and a guest cannot start anything.
        HostedSession host = Host();
        Session guest = Joined(host);
        Lobby b = new Lobby(false);
        LobbyState two = new LobbyState { Battle = new BattleSettings { Map = 2 } };
        LobbyState three = new LobbyState { Battle = new BattleSettings { Map = 3 } };
        host.Guest.SendLobby(two);
        host.Guest.SendStart();
        host.Guest.SendLobby(three);
        Check(Until(() => guest.PeerLobby.Battle.Map == 3, guest.Update), "arrives");
        b.Update(guest, true);
        Check(!b.TakeStart(), "not ready");
        b.SetReady(true);
        host.Guest.SendLobby(two);
        host.Guest.SendStart();
        three.Sub = 1;
        host.Guest.SendLobby(three);
        Check(Until(() => guest.PeerLobby.Sub == 1, guest.Update), "arrives");
        Check(!b.TakeStart(), "another duel than agreed");
        guest.SendStart();
        Check(Until(() => host.Guest == null, host.Update) && Log.Exists(l => l.Contains("unexpected start")), "guest start");
        host.Stop();
        Refused(() => LobbyState.Unpack(new byte[LobbyState.Size - 1]));
        byte[] bad = new byte[LobbyState.Size];
        bad[LobbyState.Size - 1] = 2;
        Refused(() => LobbyState.Unpack(bad));
    }

    private static void BadCombat()
    {
        byte[] good = WeaponState.Pack(new[] { new WeaponState { Y = 999f }, new WeaponState { Id = 1, Y = 999f } });
        WeaponState.Unpack(good);
        foreach (float bad in new[] { float.NaN, float.PositiveInfinity, -1e30f, 1e30f })
        {
            for (int at = 4; at < 28; at += 4)
            {
                byte[] body = (byte[])good.Clone();
                Buffer.BlockCopy(BitConverter.GetBytes(bad), 0, body, at, 4);
                Refused(() => WeaponState.Unpack(body));
            }
            Refused(() => CombatEvent.Unpack(Kind.Damage, new CombatEvent { Kind = Kind.Damage, Damage = bad }.Pack()));
            Refused(() => CombatEvent.Unpack(Kind.Countermeasure,
                new CombatEvent { Kind = Kind.Countermeasure, X = bad, Y = 999f }.Pack()));
        }
        byte[] flag = (byte[])good.Clone();
        flag[28] = 16;
        Refused(() => WeaponState.Unpack(flag));
        Refused(() => WeaponState.Unpack(WeaponState.Pack(new[] { new WeaponState { Y = 999f }, new WeaponState { Y = 999f } })));
        WeaponState high = new WeaponState { Y = WeaponState.Highest, Speed = WeaponState.Fastest };
        WeaponState.Unpack(WeaponState.Pack(new[] { high }));
        high.Y = 2001f;
        Refused(() => WeaponState.Unpack(WeaponState.Pack(new[] { high })));
        high.Y = 1000f;
        high.Speed = 41f;
        Refused(() => WeaponState.Unpack(WeaponState.Pack(new[] { high })));
        Refused(() => WeaponState.Unpack(new byte[WeaponState.Size + 1]));
        Refused(() => WeaponState.Unpack(new byte[WeaponState.Size * (WeaponState.MaxPerMessage + 1)]));
        Refused(() => CombatEvent.Unpack(Kind.WeaponGone, new byte[] { 1, 0, 2 }));
        Refused(() => CombatEvent.Unpack(Kind.WeaponGone, new byte[4]));
        Random random = new Random(3);
        for (int i = 0; i < 20000; i++)
        {
            byte[] noise = new byte[random.Next(0, Wire.MaxMessage)];
            random.NextBytes(noise);
            Try(() => WeaponState.Unpack(noise));
            Try(() => EnemyReport.Unpack(noise));
            Try(() => LobbyState.Unpack(noise));
            Try(() => CombatEvent.Unpack((Kind)random.Next(15, 18), noise));
            Try(() => CombatEvent.Unpack(Kind.Marker, noise));
            Try(() => Suggestion.Unpack(noise));
        }
    }

    private static void Modpacks()
    {
        Modpack[] mine = { Pack("DotMod", "v0.4b", 1), Pack("Mod in override", "3 ships and subs", 1) };
        Modpack[] theirs = { Pack("Converted submarines", "46 ships and subs", 1), Pack("DotMod", "v0.4c", 2) };
        string text = Modpack.Compare(mine, theirs, "Ann");
        Check(text == " You are missing: Converted submarines (46 ships and subs)."
            + " Ann is missing: Mod in override (3 ships and subs). Different: DotMod (you: v0.4b, Ann: v0.4c).", text);
        Check(Modpack.Compare(mine, mine, "Ann") == "", "same packs");

        byte[] packed = Modpack.Pack(theirs);
        Check(Modpack.Compare(Modpack.Unpack(packed, 0), theirs, "Ann") == "", "packs survive the trip");
        for (int size = 0; size < packed.Length; size++)
        {
            Refused(() => Modpack.Unpack(Wire.Slice(packed, 0, size), 0));
        }
        Refused(() => Modpack.Unpack(Wire.Join(packed, new byte[1]), 0));
        Refused(() => Modpack.Unpack(new byte[] { 7 }, 0));
        byte[] markup = (byte[])packed.Clone();
        markup[2] = (byte)'<';
        Refused(() => Modpack.Unpack(markup, 0));

        string full = new string('x', Modpack.MaxText);
        Modpack[] most = new Modpack[Modpack.MaxPacks + 1];
        for (int i = 0; i < most.Length; i++)
        {
            most[i] = Pack(full, full, 1);
        }
        Identity largest = new Identity(new string('x', Wire.MaxName), new byte[16], new byte[32], most);
        byte[] message = Wire.PackIdentity(Kind.Reject, largest, new byte[32], new byte[32], new byte[32]);
        Check(message.Length + 1 <= Wire.MaxMessage, "the longest introduction fits, was " + message.Length);
    }

    private static void Refusals()
    {
        HostedSession host = Host();
        RefusedWith(host, new byte[8], null, "join code is wrong");
        Session guest = Joined(host);
        RefusedWith(host, null, null, "already has two");
        guest.Leave();
        Until(() => host.Guest == null, host.Update);
        RefusedWith(host, null, Player("Friend", code: 9), "different game version");
        RefusedWith(host, null, Player("Friend", data: 9), "Different: DotMod (some files are not the same).");
        Identity plain = new Identity("Friend", new byte[16], new byte[32], new[] { Pack("Cold Waters itself", "", 1) });
        RefusedWith(host, null, plain, "You are missing: DotMod (v0.4c).");
        Check(Log.Exists(l => l.Contains("Friend could not join") && l.Contains("Friend is missing: DotMod (v0.4c).")),
            "the host is told too");
        Raw old = new Raw(host);
        old.Send(Wire.Message(Kind.Hello, Encoding.ASCII.GetBytes("CWMP"), new byte[] { 99, 0 }));
        Check(old.Closes(host) && Log.Exists(l => l.Contains("different version")), "other version");
        host.Stop();
    }

    private static void RefusedWith(HostedSession host, byte[] secret, Identity me, string reason)
    {
        Session guest = Guest(host, secret, me);
        Check(Until(() => guest.Closed, host.Update, guest.Update), "should be refused: " + reason);
        Check(guest.CloseReason.Contains(reason), guest.CloseReason);
    }

    /// <summary>A visitor that sends whatever it likes.</summary>
    private sealed class Raw
    {
        public readonly Socket Socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);

        public Raw(HostedSession host, string from = "127.0.0.1")
        {
            Socket.Bind(new IPEndPoint(IPAddress.Parse(from), 0));
            Socket.Connect(IPAddress.Loopback, host.Port);
        }

        public void Send(byte[] message)
        {
            Socket.Send(Wire.Join(BitConverter.GetBytes((ushort)message.Length), message));
        }

        public bool Closes(HostedSession host)
        {
            byte[] buffer = new byte[4096];
            return Until(() =>
            {
                try
                {
                    return Socket.Poll(0, SelectMode.SelectRead) && Socket.Receive(buffer) == 0;
                }
                catch (SocketException)
                {
                    return true;
                }
            }, host.Update);
        }
    }

    /// <summary>A network cable between two players that can be cut, with Steam's habit of keeping one link per pair.</summary>
    private sealed class Cable
    {
        public readonly Queue<byte[]> ToHost = new Queue<byte[]>();
        public readonly Queue<byte[]> ToGuest = new Queue<byte[]>();
        public bool Cut;

        public sealed class End : ILink
        {
            private readonly Cable cable;
            private readonly bool host;
            public bool Open = true;

            public End(Cable cable, bool host)
            {
                this.cable = cable;
                this.host = host;
            }

            public bool Alive { get { return Open; } }

            public void Send(byte[] message)
            {
                Check(message.Length <= Wire.MaxMessage, "message size");
                if (Open && !cable.Cut)
                {
                    (host ? cable.ToGuest : cable.ToHost).Enqueue(message);
                }
            }

            public bool TryReceive(out byte[] message)
            {
                Queue<byte[]> from = host ? cable.ToHost : cable.ToGuest;
                message = Open && from.Count > 0 ? from.Dequeue() : null;
                return message != null;
            }

            public void Close() { Open = false; }
        }
    }

    /// <summary>Sends numbered events both ways while the connection breaks again and again. All must arrive once, in order.</summary>
    private static void Reconnects()
    {
        HostedSession host = Host();
        TcpLink link = null;
        Func<ILink> dial = () => link = new TcpLink(IPAddress.Loopback, host.Port);
        Session guest = new Session(dial(), false, Secret, Player("Friend"), () => now, dial);
        Check(Until(() => guest.Connected && host.Guest != null, host.Update, guest.Update), "should connect");
        Session seat = host.Guest;
        guest.SendMission(6);
        seat.SendMission(6);
        ushort sentUp = 0, sentDown = 0, gotUp = 0, gotDown = 0;
        int cuts = 0;
        bool seen = false;
        for (int i = 1; i <= 3000; i++)
        {
            now += 0.05;
            if (i <= 2600 && i % 10 == 0)
            {
                guest.SendEvent(new CombatEvent { Kind = Kind.WeaponGone, WeaponId = ++sentUp });
                seat.SendEvent(new CombatEvent { Kind = Kind.WeaponGone, WeaponId = ++sentDown });
            }
            if (i % 500 == 250)
            {
                guest.SendEvent(new CombatEvent { Kind = Kind.WeaponGone, WeaponId = ++sentUp });
                link.Close();
                cuts++;
            }
            guest.Update();
            host.Update();
            Check(host.Guest == seat && guest.Connected, "both keep the session, step " + i);
            seen |= guest.Reconnecting && seat.Reconnecting;
            CombatEvent e;
            while (seat.TryNextEvent(out e))
            {
                Check(e.WeaponId == ++gotUp, "order up");
            }
            while (guest.TryNextEvent(out e))
            {
                Check(e.WeaponId == ++gotDown, "order down");
            }
            Thread.Sleep(guest.Reconnecting ? 2 : 0);
        }
        Check(cuts == 6 && seen, "was cut " + cuts);
        Check(gotUp == sentUp && gotDown == sentDown, "all arrived: " + gotUp + "/" + sentUp + ", " + gotDown + "/" + sentDown);
        Check(guest.PeerMission == 6 && seat.PeerMission == 6, "still in the mission");

        // The host has not noticed the loss when the guest is back, and a clean goodbye still ends it.
        Check(!guest.Reconnecting && !seat.Reconnecting, "connected at the end");
        guest.Leave();
        Check(Until(() => host.Guest == null, host.Update), "leaving ends it at once");
        host.Stop();
    }

    /// <summary>Messages vanish without any sign, and the host's link stays the same one.</summary>
    private static void ReconnectsThroughSteam()
    {
        HostedSession host = Host();
        Cable cable = new Cable();
        host.Add(new Cable.End(cable, true));
        Func<ILink> dial = () => new Cable.End(cable, false);
        Session guest = new Session(dial(), false, Secret, Player("Friend"), () => now, dial);
        Check(Until(() => guest.Connected && host.Guest != null, host.Update, guest.Update), "should connect");
        Session seat = host.Guest;
        guest.SendMission(6);
        seat.SendMission(6);
        Until(() => false, () => now += 0.01, guest.Update, host.Update);
        cable.Cut = true;
        guest.SendEvent(new CombatEvent { Kind = Kind.WeaponGone, WeaponId = 1, Hit = true });
        double until = now + 30;
        while (now < until)
        {
            now += 0.1;
            seat.SendState(Somewhere());
            guest.Update();
            host.Update();
        }
        Check(guest.Reconnecting && host.Guest == seat, "the guest noticed the silence");
        // Old messages are still on the way when the cable works again.
        cable.Cut = false;
        for (int i = 0; i < 50; i++)
        {
            seat.SendState(Somewhere());
        }
        CombatEvent e = new CombatEvent();
        Check(Until(() => host.Guest != null && host.Guest.TryNextEvent(out e), () => now += 0.05, guest.Update, host.Update),
            "the hit arrives late");
        Check(e.WeaponId == 1 && e.Hit && host.Guest == seat && !guest.Reconnecting, "same session");
        host.Stop();
        Check(Until(() => guest.Closed, guest.Update) && guest.CloseReason.Contains("left"), guest.CloseReason);
    }

    private static void ReconnectTooLate()
    {
        HostedSession host = Host();
        Cable cable = new Cable();
        Cable.End hostEnd = new Cable.End(cable, true);
        host.Add(hostEnd);
        bool reachable = false;
        Cable.End guestEnd = new Cable.End(cable, false);
        Session guest = new Session(guestEnd, false, Secret, Player("Friend"), () => now,
            () => reachable ? new TcpLink(IPAddress.Loopback, host.Port) : null);
        Check(Until(() => guest.Connected && host.Guest != null, host.Update, guest.Update), "should connect");
        hostEnd.Close();
        host.Update();
        Check(host.Guest.Reconnecting && host.Guest.SecondsLeft == 60, "the host waits, " + host.Guest.SecondsLeft);
        now += Session.ReconnectSeconds / 2;
        guestEnd.Close();
        guest.Update();
        RefusedWith(host, null, null, "already has two"); // The seat is kept.
        now += Session.ReconnectSeconds / 2 + 1;
        host.Update();
        Check(host.Guest == null && Log.Exists(l => l.Contains("Lost the connection to Friend")), "the host gives up");
        reachable = true;
        Check(Until(() => guest.Closed, guest.Update, host.Update) && guest.CloseReason.Contains("Join again"), guest.CloseReason);
        Joined(host);
        host.Stop();

        HostedSession gone = Host();
        guest = new Session(new TcpLink(IPAddress.Loopback, gone.Port), false, Secret, Player("Friend"), () => now, () => null);
        Check(Until(() => guest.Connected && gone.Guest != null, gone.Update, guest.Update), "should connect");
        now += Session.RedialSilenceSeconds + 1;
        guest.Update();
        now += Session.ReconnectSeconds + 1;
        guest.Update();
        Check(guest.Closed && guest.CloseReason.Contains("Lost the connection"), "the guest gives up");
        gone.Stop();
    }

    /// <summary>Someone else with the join code cannot take the place of a player who lost the connection.</summary>
    private static void ReconnectImpostor()
    {
        HostedSession host = Host();
        Joined(host);
        Session seat = host.Guest;
        Raw raw = new Raw(host);
        byte[] nonce = Wire.RandomBytes(32), buffer = new byte[1024];
        raw.Send(Wire.PackHello(nonce));
        Check(Until(() => raw.Socket.Available >= 35, host.Update), "challenge");
        raw.Socket.Receive(buffer, 35, SocketFlags.None);
        byte[] join = Wire.PackIdentity(Kind.Join, Player("Bad"), Wire.Key(Secret), Wire.Slice(buffer, 3, 32), nonce);
        raw.Send(Wire.Message(Kind.Join, Wire.RandomBytes(Wire.ProofSize), Wire.Slice(join, 1, join.Length - 1)));
        Check(Until(() => Log.Exists(l => l.Contains("too late")), host.Update), "refused");
        Check(host.Guest == seat && !seat.Reconnecting, "the player keeps the seat");
        host.Stop();
    }

    /// <summary>A friend who drops and takes back the seat all the time cannot pile up connections or messages.</summary>
    private static void ReconnectFlood()
    {
        HostedSession host = Host();
        byte[] key = Wire.Key(Secret), resumeKey = null;
        List<Raw> raws = new List<Raw>(); // Kept, so that none of them is closed.
        int rounds = 0;
        for (; rounds < 100 && (rounds == 0 || host.Guest != null); rounds++)
        {
            Raw raw = new Raw(host);
            raws.Add(raw);
            byte[] nonce = Wire.RandomBytes(32), buffer = new byte[1024];
            raw.Send(Wire.PackHello(nonce));
            Check(Until(() => raw.Socket.Available >= 35, host.Update), "challenge");
            raw.Socket.Receive(buffer, 35, SocketFlags.None);
            byte[] hostNonce = Wire.Slice(buffer, 3, 32);
            byte[] join = Wire.PackIdentity(Kind.Join, Player("Bad"), key, hostNonce, nonce);
            byte[] proof = resumeKey == null ? new byte[32] : Wire.Mac(resumeKey, "resume", hostNonce, nonce);
            resumeKey = resumeKey ?? Wire.Mac(key, "resume key", hostNonce, nonce);
            raw.Send(Wire.Message(Kind.Join, proof, Wire.Slice(join, 1, join.Length - 1)));
            Check(Until(() => raw.Socket.Available > 0, host.Update), "answer");
            raw.Send(Wire.PackHello(nonce)); // Starts anew on the link that has the seat.
            Until(() => host.Guest == null || host.Guest.Reconnecting, host.Update);
        }
        Check(rounds > 5 && rounds < 20, "is dropped after a few times, was " + rounds);
        host.Stop();
    }

    private static void SilentVisitors()
    {
        HostedSession host = Host();
        List<Raw> silent = new List<Raw>();
        for (int i = 0; i < HostedSession.MaxPerAddress; i++)
        {
            silent.Add(new Raw(host));
        }
        Until(() => false, host.Update);
        Raw extra = new Raw(host);
        Check(extra.Closes(host), "one too many");
        // Someone else can still join, over the network or through Steam.
        Raw other = new Raw(host, "127.0.0.2");
        other.Send(Wire.PackHello(new byte[32]));
        Check(Until(() => other.Socket.Available >= 35, host.Update), "another address is answered");
        FakeSteamLink steam = new FakeSteamLink();
        for (int i = 0; i < HostedSession.MaxConnecting + 5; i++)
        {
            Raw stranger = new Raw(host, "127.0.0." + (3 + i));
            silent.Add(stranger);
            host.Update();
        }
        Until(() => false, host.Update);
        host.Add(steam);
        Check(steam.Alive, "Steam has places of its own");
        now = Session.HandshakeSeconds + 1;
        foreach (Raw visitor in silent)
        {
            Check(visitor.Closes(host), "silent visitor dropped");
        }
        Joined(host);
        host.Stop();
    }

    private sealed class FakeSteamLink : ILink
    {
        public bool Alive { get; private set; }

        public FakeSteamLink() { Alive = true; }

        public void Send(byte[] message) { }

        public bool TryReceive(out byte[] message) { message = null; return false; }

        public void Close() { Alive = false; }
    }

    private static void ConnectionFlood()
    {
        HostedSession host = Host();
        for (int i = 0; i < 300; i++)
        {
            Raw visitor = new Raw(host);
            visitor.Socket.Send(new byte[] { 0, 0 });
            Check(visitor.Closes(host), "visitor " + i);
        }
        Check(Log.Count > 0 && Log.Count <= 20, "log lines: " + Log.Count);
        int before = Log.Count;
        Joined(host);
        Check(Log.Count == before + 1 && Log[before].Contains("joined"), "the friend is still announced");
        host.Stop();
    }

    /// <summary>A friend with the right code whose game sends nonsense in every kind of message.</summary>
    private static void HostileFriend()
    {
        Random random = new Random(4);
        for (int round = 0; round < 150; round++)
        {
            HostedSession host = Host();
            Channel channel;
            Raw raw = Intruder(host, out channel);
            raw.Send(channel.Seal(Kind.Mission, new byte[] { 6, 0, 0, 0 }));
            for (int i = 0; i < 20; i++)
            {
                int[] sizes = { 0, 1, 6, 10, 3, 4, 5, 12, 14, 34, 29, 58, random.Next(0, 490) };
                byte[] body = new byte[sizes[random.Next(sizes.Length)]];
                if (random.Next(3) > 0)
                {
                    random.NextBytes(body);
                }
                try
                {
                    raw.Send(channel.Seal((Kind)random.Next(0, 30), body));
                }
                catch (SocketException)
                {
                    break; // Already thrown out.
                }
                host.Update();
            }
            host.Update();
            host.Stop();
            raw.Socket.Close();
        }
    }

    private static void Hidden()
    {
        byte[] key = new byte[32], nonce = new byte[32], body = new byte[300], read;
        Channel host = new Channel(key, nonce, nonce, true), guest = new Channel(key, nonce, nonce, false);
        byte[] first = host.Seal(Kind.State, body), second = host.Seal(Kind.State, body);
        Check(BitConverter.ToString(first).IndexOf("00-00-00-00") < 0, "the content shows");
        Check(!Wire.SameBytes(first, second), "the same content looks the same twice");
        Check(!Wire.SameBytes(first, guest.Seal(Kind.State, body)), "both directions look the same");
        Check(guest.Open(first, out read) == Kind.State && Wire.SameBytes(read, body), "opens");
        Check(guest.Open(second, out read) == Kind.State && Wire.SameBytes(read, body), "opens the next");
    }

    private static void BadSizes()
    {
        HostedSession host = Host();
        foreach (byte[] start in new[] { new byte[] { 0, 0 }, new byte[] { 255, 255 }, new byte[] { 1, 2 } })
        {
            Raw visitor = new Raw(host);
            visitor.Socket.Send(start);
            Check(visitor.Closes(host), "size " + start[0] + "," + start[1]);
        }
        Check(Log.FindAll(l => l.Contains("is not allowed")).Count == 3, "said why");
        host.Stop();
    }

    /// <summary>Speaks the handshake by hand, so that it can misbehave afterwards.</summary>
    private static Raw Intruder(HostedSession host, out Channel channel)
    {
        Raw raw = new Raw(host);
        byte[] nonce = Wire.RandomBytes(32);
        raw.Send(Wire.PackHello(nonce));
        byte[] buffer = new byte[1024];
        Check(Until(() => raw.Socket.Available >= 35, host.Update), "challenge");
        raw.Socket.Receive(buffer, 35, SocketFlags.None);
        byte[] hostNonce = Wire.Slice(buffer, 3, 32);
        byte[] join = Wire.PackIdentity(Kind.Join, Player("Bad"), Wire.Key(Secret), hostNonce, nonce);
        raw.Send(Wire.Message(Kind.Join, new byte[Wire.ProofSize], Wire.Slice(join, 1, join.Length - 1)));
        Check(Until(() => host.Guest != null, host.Update), "joined");
        channel = new Channel(Wire.Key(Secret), hostNonce, nonce, false);
        return raw;
    }

    private static void BadPlayerAfterJoining()
    {
        HostedSession host = Host();
        foreach (string attack in new[] { "forged", "replayed", "unknown", "welcome", "bad mission", "short", "bad count" })
        {
            Channel channel;
            Raw raw = Intruder(host, out channel);
            byte[] ping = channel.Seal(Kind.Ping, new byte[4]);
            if (attack == "forged")
            {
                ping[ping.Length - 1] ^= 1;
            }
            raw.Send(attack == "short" ? new byte[] { 1 } : ping);
            if (attack == "replayed")
            {
                raw.Send(ping);
            }
            else if (attack == "unknown")
            {
                raw.Send(channel.Seal((Kind)200, new byte[0]));
            }
            else if (attack == "welcome")
            {
                raw.Send(channel.Seal(Kind.Welcome, new byte[100]));
            }
            else if (attack == "bad count")
            {
                raw.Send(channel.Seal(Kind.Ping, new byte[] { 200, 0, 0, 0 }));
            }
            else if (attack == "bad mission")
            {
                raw.Send(channel.Seal(Kind.Mission, new byte[3]));
            }
            Check(raw.Closes(host) && host.Guest == null, attack);
            Check(Log.Exists(l => l.Contains("bad message")), attack);
            Log.Clear();
        }
        Joined(host);
        host.Stop();
    }

    private static void Campaigns()
    {
        CampaignSettings campaign = new CampaignSettings
        {
            Battles = 6, Enemies = 2, Difficulty = 0, Growing = true, Opponents = 300, Map = 0, Seed = -5, Cleared = 4,
        };
        CampaignSettings read = CampaignSettings.Unpack(campaign.Pack());
        Check(read.Equals(campaign), "same after packing");
        Check(!read.Finished && read.EnemiesIn(3) == 5 && read.EnemiesIn(19) == BattleSettings.MaxEnemies, "numbers");
        foreach (int[] bad in new[]
        {
            new[] { 0, 2 }, new[] { 1, 0 }, new[] { 1, 21 }, new[] { 2, 0 }, new[] { 2, 9 }, new[] { 3, 4 },
            new[] { 4, 7 }, new[] { 5, 2 },
        })
        {
            byte[] body = campaign.Pack();
            body[bad[0]] = (byte)bad[1];
            Refused(() => CampaignSettings.Unpack(body));
        }
        Refused(() => CampaignSettings.Unpack(new byte[CampaignSettings.Size - 1]));

        ushort[] maps = { 1, 5, 9, 12, 30, 31 };
        byte[] pool = { 40, 41, 42, 43, 44, 45, 46, 47, 48, 49 }; // The easiest first.
        List<ushort> seen = new List<ushort>();
        for (byte difficulty = 0; difficulty < 4; difficulty++)
        {
            campaign.Difficulty = difficulty;
            for (byte cleared = 0; cleared < campaign.Battles; cleared++)
            {
                campaign.Cleared = cleared;
                BattleSettings battle = campaign.NextBattle(maps, pool, 4, 5, 6, 7);
                Check(battle.Same(campaign.NextBattle(maps, pool, 4, 5, 6, 7)), "a second try is the same battle");
                Check(battle.Same(BattleSettings.Unpack(battle.Pack())), "same after packing");
                Check(battle.Enemies.Length == cleared + 2 && battle.Battle == cleared + 1, "enemies");
                Check(battle.Time < 4 && battle.Weather < 5 && battle.Sea < 6 && battle.Layer < 7, "scene");
                foreach (byte enemy in battle.Enemies)
                {
                    Check(Array.IndexOf(pool, enemy) >= 0, "from the pool");
                    Check(difficulty != 0 || enemy <= 46, "easy enemy " + enemy);
                    Check(difficulty != 3 || enemy >= 43, "elite enemy " + enemy);
                }
                if (difficulty == 0)
                {
                    Check(!seen.Contains(battle.Map), "every battle on another map");
                    seen.Add(battle.Map);
                }
            }
        }
        campaign.Cleared = 1;
        campaign.Map = 9;
        BattleSettings chosen = campaign.NextBattle(maps, new byte[] { 3 }, 1, 1, 1, 1);
        Check(chosen.Map == 9 && chosen.Enemies[2] == 3, "chosen map and one kind of enemy");
        foreach (int[] bad in new[]
        {
            new[] { 10, 0 }, new[] { 10, 7 }, new[] { 11, 21 }, new[] { 12, 4 }, new[] { 13, 0 }, new[] { 13, 9 },
        })
        {
            byte[] body = chosen.Pack();
            body[bad[0]] = (byte)bad[1];
            Refused(() => BattleSettings.Unpack(body));
        }
    }

    private static EnemyState Enemy(int index, bool sinking)
    {
        return new EnemyState { Index = (byte)index, Sub = Somewhere(), Damage = 0.5f, Sinking = sinking };
    }

    private static void EnemyReports()
    {
        HostedSession host = Host();
        Session guest = Joined(host);
        guest.SendMission(6);
        host.Guest.SendMission(6);
        EnemyReport full = new EnemyReport { TimeMs = 77, GuestCommands = 0xF0, Enemies = new EnemyState[8] };
        for (int i = 0; i < 8; i++)
        {
            full.Enemies[i] = Enemy(i, i == 3);
        }
        host.Guest.SendEnemies(full);
        Check(Until(() => guest.PeerEnemiesCount == 1, host.Update, guest.Update), "a full report fits in a message");
        EnemyState got = guest.PeerEnemies.Enemies[3];
        Check(guest.PeerEnemies.GuestCommands == 0xF0 && got.Index == 3 && got.Sinking && got.Damage == 0.5f
            && got.Sub.TimeMs == 77 && got.Sub.X == 10.5f && got.Sub.Speed == 1f, "values");
        guest.SendBattleWon(2);
        Check(Until(() => host.Guest.TakeBattleWon() == 2, host.Update, guest.Update), "result arrives");
        Check(host.Guest.TakeBattleWon() == 0, "only once");

        byte[] twice = new EnemyReport { Enemies = new[] { Enemy(1, false), Enemy(1, false) } }.Pack();
        Refused(() => EnemyReport.Unpack(twice));
        Refused(() => EnemyReport.Unpack(new byte[4]));
        Refused(() => EnemyReport.Unpack(new byte[EnemyReport.MaxSize + EnemyState.Size]));
        Refused(() => EnemyReport.Unpack(new byte[6]));
        foreach (int[] bad in new[] { new[] { 5, 8 }, new[] { 34, 7 }, new[] { 35, 4 }, new[] { 40, 2 } })
        {
            byte[] body = new EnemyReport { Enemies = new[] { Enemy(1, false) } }.Pack();
            body[bad[0]] = (byte)bad[1];
            Refused(() => EnemyReport.Unpack(body));
        }

        guest.SendEnemies(new EnemyReport { GuestCommands = 1, Enemies = new EnemyState[0] });
        Check(Until(() => host.Guest == null, host.Update) && Log.Exists(l => l.Contains("only the host decides")),
            "a guest cannot take enemies");
        host.Stop();
    }

    private static void HostWinsAlone()
    {
        HostedSession host = Host();
        Session guest = Joined(host);
        host.Guest.SendBattleWon(1);
        Check(Until(() => guest.Closed, host.Update, guest.Update)
            && guest.CloseReason.Contains("unexpected battle result"), "only a guest reports a win");
        host.Stop();
    }

    /// <summary>The simulated friend escorts the host, and its torpedo reaches the enemy, not the host.</summary>
    private static void SimulatedFriendHelps()
    {
        HostedSession host = Host();
        SimulatedFriend friend = new SimulatedFriend(host.Port, Secret, Player("Frank"), () => now, () => Carries(7, 8));
        Lobby lobby = new Lobby(true);
        BattleSettings battle = new BattleSettings { Map = 3, Battle = 1, Battles = 1, Enemies = new byte[] { 5 } };
        lobby.SetUp(battle);
        Check(Until(() => lobby.CanStart, () => now += 0.1, host.Update, friend.Update,
            () => lobby.Update(host.Guest, true)), "ready");
        Session session = host.Guest;
        session.SendMission(6);
        SubState me = Somewhere();
        EnemyState enemy = Enemy(0, false);
        enemy.Sub.X = me.X + 50;
        bool reached = false;
        bool ownPassed = true;
        bool marked = false;
        for (int i = 0; i < 6000 && !reached; i++)
        {
            now += 0.1;
            me.Z += 0.004f;
            session.SendState(me);
            session.SendEnemies(new EnemyReport { TimeMs = (uint)(now * 1000), Enemies = new[] { enemy } });
            WeaponState mine = new WeaponState
            {
                Id = 1, Type = 7, X = session.PeerState.X, Y = Math.Max(900f, session.PeerState.Y), Z = session.PeerState.Z,
                Flags = WeaponFlags.Searching,
            };
            session.SendWeapons(new[] { mine });
            friend.Update();
            host.Update();
            CombatEvent e;
            while (session.TryNextEvent(out e))
            {
                ownPassed &= e.Kind != Kind.WeaponGone;
                marked |= e.Kind == Kind.Marker && e.Idea == Idea.Attack && e.Enemy == 1 && e.X == enemy.Sub.X;
            }
            foreach (WeaponState weapon in session.PeerWeapons)
            {
                Check((weapon.Flags & WeaponFlags.Homing) == 0, "it is not after the host");
                reached |= Math.Abs(weapon.X - enemy.Sub.X) < 1 && Math.Abs(weapon.Z - enemy.Sub.Z) < 1;
            }
        }
        Check(reached, "its torpedo reaches the enemy");
        Check(marked, "it marks the enemy on the map");
        Check(ownPassed, "the host's own torpedo does not hit it");
        SubState at = session.PeerState;
        Check(Math.Abs(at.X - me.X) + Math.Abs(at.Z - me.Z) < 25, "it stays close");
        friend.Stop();
        host.Stop();
    }

    private static void BadPositions()
    {
        foreach (float bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, 1e30f, -1e30f, 5001f })
        {
            for (int field = 0; field < 7; field++)
            {
                byte[] body = Somewhere().Pack();
                Buffer.BlockCopy(BitConverter.GetBytes(bad), 0, body, 4 + field * 4, 4);
                Refused(() => SubState.Unpack(body));
            }
        }
        foreach (int[] bad in new[] { new[] { 32, 7 }, new[] { 32, 255 }, new[] { 33, 77 } })
        {
            byte[] body = Somewhere().Pack();
            body[bad[0]] = (byte)bad[1];
            Refused(() => SubState.Unpack(body));
        }
        Refused(() => SubState.Unpack(new byte[SubState.Size + 1]));
        SubState.Unpack(Somewhere().Pack());
    }

    private static void Refused(Action read)
    {
        try
        {
            read();
        }
        catch (ProtocolException)
        {
            return;
        }
        throw new Exception("accepted a bad value");
    }

    private static void GuestChecksHost()
    {
        // A stranger who answers in the host's place, without the secret, must not be trusted.
        HostedSession impostor = new HostedSession(0, new byte[8], Player("Frank"), () => now, Log.Add);
        Session guest = Guest(impostor);
        Check(Until(() => guest.Closed, impostor.Update, guest.Update) && !guest.Connected, "impostor refused");
        impostor.Stop();

        TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        guest = new Session(new TcpLink(IPAddress.Loopback, port), false, Secret, Player("Friend"), () => now, null);
        Until(() => listener.Pending(), guest.Update);
        TcpLink link = new TcpLink(listener.AcceptSocket());
        link.Send(Wire.Message(Kind.Challenge, new byte[32]));
        link.Send(Wire.PackIdentity(Kind.Welcome, Player("Frank"), new byte[32], new byte[32], new byte[32]));
        Check(Until(() => guest.Closed, guest.Update) && guest.CloseReason.Contains("secret"), "forged welcome");
        listener.Stop();

        guest = new Session(new TcpLink(IPAddress.Loopback, port), false, Secret, Player("Friend"), () => now, null);
        Check(Until(() => guest.Closed, guest.Update) && guest.CloseReason.Contains("Could not reach"), "nobody there");
    }

    private static void Flood()
    {
        HostedSession host = Host();
        Session guest = Joined(host);
        Until(() => guest.Closed || host.Guest == null, () => guest.SendState(Somewhere()),
            () => guest.SendState(Somewhere()), () => guest.SendState(Somewhere()), () => guest.SendState(Somewhere()),
            host.Update, guest.Update);
        Check(host.Guest == null && Log.Exists(l => l.Contains("too many messages")), "flood stopped");
        host.Stop();
    }

    private static void StalledReader()
    {
        HostedSession host = Host();
        Channel channel;
        Intruder(host, out channel);
        for (int i = 0; i < 500000 && !host.Guest.Reconnecting; i++)
        {
            host.Guest.SendState(Somewhere());
            if (i % 1000 == 0)
            {
                host.Update();
            }
        }
        Check(host.Guest.Reconnecting, "a player who stops reading is cut off");
        now += Session.ReconnectSeconds + 1;
        host.Update();
        Check(host.Guest == null, "and dropped");
        host.Stop();
    }

    private static void FreezeIsForgiven()
    {
        HostedSession host = Host();
        Session guest = Joined(host);
        guest.SendMission(6);
        for (int i = 0; i < 600; i++)
        {
            guest.SendState(Somewhere());
        }
        now = 60;
        Check(Until(() => host.Guest.PeerStateCount == 600, host.Update), "caught up after 60 s");
        now = 60 + Session.SilenceSeconds + 1;
        host.Update();
        Check(host.Guest == null, "gone after " + Session.SilenceSeconds + " s of silence");
        host.Stop();
    }

    private static void Garbage()
    {
        Random random = new Random(1);
        byte[] key = new byte[32];
        byte[] nonce = new byte[32];
        byte[] join = Wire.PackIdentity(Kind.Join, Player("Frank"), key, nonce, nonce);
        join = Wire.Slice(join, 1, join.Length - 1);
        byte[] state = Somewhere().Pack();
        Channel channel = new Channel(key, nonce, nonce, true);
        for (int i = 0; i < 20000; i++)
        {
            byte[] noise = new byte[random.Next(0, Wire.MaxMessage)];
            random.NextBytes(noise);
            byte[] changedJoin = (byte[])join.Clone();
            changedJoin[random.Next(join.Length)] ^= (byte)random.Next(1, 256);
            byte[] changedState = (byte[])state.Clone();
            changedState[random.Next(state.Length)] = (byte)random.Next(256);
            bool proven;
            byte[] ignored;
            Try(() => { Wire.UnpackIdentity(Kind.Join, noise, key, nonce, nonce, out proven); });
            Try(() =>
            {
                Wire.UnpackIdentity(Kind.Join, changedJoin, key, nonce, nonce, out proven);
                Check(!proven, "changed introduction accepted");
            });
            Try(() => SubState.Unpack(noise));
            Try(() => SubState.Unpack(changedState));
            Try(() => Wire.UnpackHello(noise, out ignored));
            Try(() => { channel.Open(noise, out ignored); Check(false, "noise accepted"); });
        }
    }

    private static void Try(Action read)
    {
        try
        {
            read();
        }
        catch (ProtocolException)
        {
            // Expected. Any other exception fails the test.
        }
    }

    private static void GarbageOnTheWire()
    {
        HostedSession host = Host();
        Random random = new Random(2);
        for (int i = 0; i < 150; i++)
        {
            Raw visitor = new Raw(host);
            byte[] noise = new byte[random.Next(1, 1500)];
            random.NextBytes(noise);
            visitor.Socket.Send(noise);
            visitor.Socket.Shutdown(SocketShutdown.Send);
            Check(visitor.Closes(host), "garbage " + i);
        }
        Joined(host);
        host.Stop();
    }

    private static void Names()
    {
        Check(Wire.CleanName("<color=red>a\n/b") == "colorreda" + "b", Wire.CleanName("<color=red>a\n/b"));
        Check(Wire.CleanName("\u4e2d\u6587") == "Player" && Wire.CleanName(null) == "Player", "fallback");
        Check(Wire.CleanName(new string('x', 99)).Length == Wire.MaxName, "length");
    }

    private static void FileHash()
    {
        string root = Path.Combine(Path.GetTempPath(), "cwhash" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root + "/default/vessels/usn");
        Directory.CreateDirectory(root + "/default/language_en");
        File.WriteAllText(root + "/default/vessels/usn/a.txt", "speed=1\r\n");
        File.WriteAllText(root + "/default/language_en/a.txt", "hello");
        File.WriteAllText(root + "/default/weapons.txt", "w");
        byte[] first = GameFiles.Hash(root);
        File.WriteAllText(root + "/default/language_en/a.txt", "bonjour");
        File.WriteAllText(root + "/default/default_keys.txt", "k");
        File.WriteAllText(root + "/default/vessels/usn/a.txt", "speed=1\n");
        Check(Wire.SameBytes(first, GameFiles.Hash(root)), "language, keys and line endings do not matter");
        File.WriteAllText(root + "/default/vessels/usn/a.txt", "speed=2\n");
        Check(!Wire.SameBytes(first, GameFiles.Hash(root)), "ship data matters");

        Directory.CreateDirectory(root + "/dotmod/ships");
        Directory.CreateDirectory(root + "/override/vessels");
        Directory.CreateDirectory(root + "/spare/vessels");
        File.WriteAllText(root + "/dotmod/config.txt", "ModVersion=Dot Mod v0.4c\r\n");
        File.WriteAllText(root + "/dotmod/ships/a.txt", "a");
        File.WriteAllText(root + "/override/vessels/New_Sub.txt", "a");
        File.WriteAllText(root + "/override/vessels/own.txt", "a");
        File.WriteAllText(root + "/override/CWMultiplayer-files.txt", "vessels/New_Sub.txt\r\n");
        File.WriteAllText(root + "/spare/vessels/b.txt", "a");
        Modpack[] packs;
        GameFiles.Hash(root, out packs);
        string found = string.Join(", ", Array.ConvertAll(packs, pack => pack.ToString()));
        Check(found == "Converted submarines (1 ship or sub), Cold Waters itself, DotMod (v0.4c), "
            + "Other mod folders (1 ship or sub), Mod in override (1 ship or sub)", found);
        Directory.Delete(root, true);
    }

    /// <summary>A pretend home router on this machine.</summary>
    private sealed class Router : IDisposable
    {
        public readonly List<string> Calls = new List<string>();
        public string ExternalAddress = "203.0.113.9";
        public int AddError;
        public string Host = "127.0.0.1";
        public string Description;
        public bool Chunked;
        private readonly UdpClient udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        private readonly HttpListener http = new HttpListener();
        private readonly int port;

        public IPEndPoint EndPoint { get { return (IPEndPoint)udp.Client.LocalEndPoint; } }

        public Router()
        {
            TcpListener free = new TcpListener(IPAddress.Loopback, 0);
            free.Start();
            port = ((IPEndPoint)free.LocalEndpoint).Port;
            free.Stop();
            Description = "<root><service><serviceType>urn:schemas-upnp-org:service:Layer3Forwarding:1</serviceType>"
                + "<controlURL>/wrong</controlURL></service><service><serviceType>urn:schemas-upnp-org:service:"
                + "WANIPConnection:1</serviceType><controlURL>/ctl</controlURL></service></root>";
            http.Prefixes.Add("http://127.0.0.1:" + port + "/");
            http.Start();
            new Thread(Udp) { IsBackground = true }.Start();
            new Thread(Http) { IsBackground = true }.Start();
        }

        private void Udp()
        {
            try
            {
                while (true)
                {
                    IPEndPoint from = null;
                    udp.Receive(ref from);
                    byte[] answer = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nLocation: http://" + Host + ":" + port
                        + "/desc.xml\r\n\r\n");
                    udp.Send(answer, answer.Length, from);
                }
            }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
        }

        private void Http()
        {
            try
            {
                while (true)
                {
                    HttpListenerContext context = http.GetContext();
                    string body = new StreamReader(context.Request.InputStream).ReadToEnd();
                    string action = context.Request.Headers["SOAPAction"] ?? string.Empty;
                    string answer = Description;
                    if (context.Request.Url.AbsolutePath == "/ctl")
                    {
                        lock (Calls)
                        {
                            Calls.Add(action + " " + body);
                        }
                        answer = "<NewExternalIPAddress>" + ExternalAddress + "</NewExternalIPAddress>";
                        if (AddError != 0 && action.Contains("AddPortMapping")
                            && !(AddError == 725 && body.Contains("<NewLeaseDuration>0<")))
                        {
                            context.Response.StatusCode = 500;
                            answer = "<errorCode>" + AddError + "</errorCode>";
                        }
                    }
                    byte[] bytes = Encoding.UTF8.GetBytes(answer);
                    context.Response.SendChunked = Chunked;
                    for (int at = 0; at < bytes.Length; at += 50)
                    {
                        context.Response.OutputStream.Write(bytes, at, Math.Min(50, bytes.Length - at));
                    }
                    context.Response.Close();
                }
            }
            catch (HttpListenerException) { }
            catch (IOException) { } // The mod hangs up on an answer that is too long.
            catch (ObjectDisposedException) { }
        }

        public PortOpener.Result Ask(out PortOpener opener)
        {
            PortOpener asked = opener = new PortOpener(27541, EndPoint);
            for (int i = 0; i < 800 && asked.State == PortOpener.Result.Working; i++)
            {
                Thread.Sleep(10);
            }
            return asked.State;
        }

        public void Dispose()
        {
            udp.Close();
            http.Close();
        }
    }

    private static void RouterOpens()
    {
        foreach (int error in new[] { 0, 725 })
        {
            using (Router router = new Router { AddError = error, Chunked = error == 0 })
            {
                PortOpener opener;
                Check(router.Ask(out opener) == PortOpener.Result.Open, "open, was " + opener.State);
                Check(opener.PublicAddress.ToString() == "203.0.113.9", "address");
                Check(router.Calls.Exists(c => c.Contains("AddPortMapping") && c.Contains("<NewInternalClient>127.0.0.1<")
                    && c.Contains("<NewExternalPort>27541<")), "asked for the right port");
                opener.Stop();
                opener.Wait(3000);
                Check(router.Calls.Exists(c => c.Contains("DeletePortMapping")), "closed again");
            }
        }
    }

    private static void RouterProblems()
    {
        PortOpener opener;
        using (Router router = new Router { AddError = 718 })
        {
            Check(router.Ask(out opener) == PortOpener.Result.Refused, "refused, was " + opener.State);
        }
        foreach (string shared in new[] { "100.70.1.1", "192.168.1.5", "0.0.0.0", "999.1.1.1" })
        {
            using (Router router = new Router { ExternalAddress = shared })
            {
                Check(router.Ask(out opener) == PortOpener.Result.NotReachable, shared + " was " + opener.State);
            }
        }
        using (Router router = new Router { Host = "198.51.100.1" })
        {
            Check(router.Ask(out opener) == PortOpener.Result.NoRouter, "points elsewhere, was " + opener.State);
        }
        using (Router router = new Router { Description = "<service>" + new string('x', 1000000) })
        {
            Check(router.Ask(out opener) == PortOpener.Result.NoRouter, "huge answer, was " + opener.State);
        }
    }

    private static void SlowRouterAnswer()
    {
        // Within the size limit, but made to keep a careless search busy for minutes.
        StringBuilder text = new StringBuilder();
        while (text.Length < 200000)
        {
            text.Append("<service>");
        }
        using (Router router = new Router { Description = text.ToString() })
        {
            PortOpener opener;
            Check(router.Ask(out opener) == PortOpener.Result.NoRouter, "was " + opener.State);
        }
    }

    private static void PublicAddresses()
    {
        foreach (string home in new[] { "10.1.1.1", "172.16.0.1", "192.168.0.1", "100.64.0.1", "127.0.0.1", "224.0.0.1" })
        {
            Check(!PortOpener.IsPublic(IPAddress.Parse(home)), home);
        }
        Check(PortOpener.IsPublic(IPAddress.Parse("8.8.8.8")) && PortOpener.IsPublic(IPAddress.Parse("172.32.0.1")), "public");
    }
}
