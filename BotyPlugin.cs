using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using OpenKogama.Api;

public sealed class BotyPlugin : IPlugin
{
    const Team Druzyna = Team.Red;   // drużyna terrorystów
    const string Bron = "VIS 100";
    const int Ile = 10;
    const int Obrazenia = 25;
    const double Przerwa = 0.8;
    const double Celnosc = 0.3;
    const float Zasieg = 10f;
    const string Plik = "plugins/data/botskin.json";

    class Bot
    {
        public INpc Npc;
        public DateTime NextShot, NextMove;
        public DateTime? DiedAt;
    }

    readonly List<Bot> bots = new();
    readonly Dictionary<IWorld, List<Vector3>> punkty = new();
    readonly Random rng = new();
    DateTime nextSpawn, nextPunkt;
    bool wlaczone = true;
    int numer;

    static object Pole(object d, string k)
    {
        if (d is IReadOnlyDictionary<string, object> a)
            return a.TryGetValue(k, out var v) ? v : null;
        if (d is IDictionary b)
            return b.Contains(k) ? b[k] : null;
        return null;
    }

    static IWorldObject ZnajdzBron(IWorld world) =>
        world.Objects.FirstOrDefault(o =>
            (Pole(Pole(o.Data, "itemData"), "Name") as string)?.Trim() == Bron);

    static List<Vector3> Baza(IWorld world) =>
        world.Objects.Where(o =>
                o.Type.Contains("Spawn", StringComparison.OrdinalIgnoreCase) &&
                Pole(o.Data, "team") is object t &&
                Convert.ToInt32(t) == (int)Druzyna)
            .Select(o => o.Position + new Vector3(0, 1, 0))
            .ToList();

    public void Load(IServer server)
    {
        server.AddCommand("botskin", (player, args) =>
        {
            if (!player.IsAdmin || player.Skin == null) return;
            Zapisz(player);
            Usun();
            player.Message("Zapisano avatar dla botów.");
        });
        server.AddCommand("botoff", (player, args) =>
        {
            if (!player.IsAdmin) return;
            wlaczone = false;
            Usun();
        });
        server.AddCommand("boton", (player, args) =>
        {
            if (player.IsAdmin) wlaczone = true;
        });
        server.AddCommand("botinfo", (player, args) =>
        {
            if (!player.IsAdmin) return;
            var bron = ZnajdzBron(player.World);
            var typy = player.World.Objects.Select(o => o.Type)
                .Where(t => t.Contains("Spawn", StringComparison.OrdinalIgnoreCase))
                .Distinct();
            player.Message($"Broń: {(bron == null ? "brak" : bron.Type)}, " +
                           $"punkty bazy: {Baza(player.World).Count}, " +
                           $"typy: {string.Join(", ", typy)}, twój team: {player.Team}");
        });

        server.Update += _ =>
        {
            var teraz = DateTime.UtcNow;
            var gracze = server.Players.Where(p => p.Position != null).ToList();

            if (teraz >= nextPunkt)
            {
                nextPunkt = teraz.AddSeconds(2);
                foreach (var p in gracze.Where(p => p.Alive))
                {
                    if (!punkty.ContainsKey(p.World)) punkty[p.World] = new();
                    var lista = punkty[p.World];
                    var poz = p.Position.Value;
                    if (lista.All(x => Vector3.Distance(x, poz) > 5)) lista.Add(poz);
                    if (lista.Count > 100) lista.RemoveAt(1);
                }
            }

            foreach (var b in bots.ToList())
            {
                if (!b.Npc.Alive) b.DiedAt ??= teraz;
                bool pusto = !gracze.Any(p => p.World == b.Npc.World);
                if (pusto || (b.DiedAt != null && (teraz - b.DiedAt.Value).TotalSeconds > 3))
                {
                    b.Npc.Remove();
                    bots.Remove(b);
                }
            }

            if (!File.Exists(Plik))
            {
                var admin = gracze.FirstOrDefault(p => p.IsAdmin && p.Skin != null);
                if (admin != null) Zapisz(admin);
            }

            if (wlaczone && File.Exists(Plik) && teraz >= nextSpawn)
            {
                nextSpawn = teraz.AddSeconds(1);
                foreach (var world in gracze.Select(p => p.World).Distinct().ToList())
                {
                    if (bots.Count(b => b.Npc.World == world) >= Ile) continue;

                    var miejsca = Baza(world);
                    if (miejsca.Count == 0 && punkty.TryGetValue(world, out var zapas))
                        miejsca = zapas;
                    if (miejsca.Count == 0) continue;

                    var skin = AvatarSkin.FromJson(File.ReadAllText(Plik));
                    var npc = world.SpawnNpc("Terrorysta " + (++numer),
                                             miejsca[rng.Next(miejsca.Count)], 0f, skin, 1f, 1);
                    npc.SetTeam(Druzyna);
                    var bron = ZnajdzBron(world);
                    if (bron != null) npc.Hold(bron);
                    bots.Add(new Bot { Npc = npc, NextShot = teraz.AddSeconds(3) });
                }
            }

            foreach (var b in bots)
            {
                var npc = b.Npc;
                if (!npc.Alive) continue;

                Vector3 oczy = npc.EyePosition;
                var cel = gracze
                    .Where(p => p.World == npc.World && p.Alive &&
                                (npc.Team == null || p.Team != Druzyna))
                    .OrderBy(p => Vector3.DistanceSquared(p.Position.Value, oczy))
                    .FirstOrDefault();

                if (cel != null)
                {
                    Vector3 tulow = cel.Position.Value + new Vector3(0, 1, 0);
                    if (Vector3.Distance(oczy, tulow) <= Zasieg &&
                        npc.World.LineOfSight(oczy, tulow))
                    {
                        npc.Stop();
                        b.NextMove = teraz;
                        if (teraz < b.NextShot) continue;
                        b.NextShot = teraz.AddSeconds(Przerwa);
                        npc.Shoot(Vector3.Normalize(tulow - oczy));
                        if (rng.NextDouble() < Celnosc)
                            cel.Damage(Obrazenia, npc);
                        continue;
                    }
                }

                if (teraz >= b.NextMove)
                {
                    b.NextMove = teraz.AddSeconds(4);
                    Vector3 dokad = cel != null && rng.NextDouble() < 0.4
                        ? cel.Position.Value
                        : oczy + new Vector3(rng.Next(-20, 21), 0, rng.Next(-20, 21));
                    npc.WalkTo(dokad);
                    if (rng.NextDouble() < 0.3) npc.Jump();
                }
            }
        };
    }

    static void Zapisz(IPlayer p)
    {
        Directory.CreateDirectory("plugins/data");
        File.WriteAllText(Plik, p.Skin.ToJson());
    }

    void Usun()
    {
        foreach (var b in bots) b.Npc.Remove();
        bots.Clear();
    }
}
