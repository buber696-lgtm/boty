using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using OpenKogama.Api;

public sealed class BotyPlugin : IPlugin
{
    const Team Druzyna = Team.Red;
    const string Bron = "VIS 100";
    const int Ile = 10, WGrupie = 3, Obrazenia = 25;
    const double Przerwa = 0.3;      // tempo VIS 100 z mapy
    const double Celnosc = 0.6;
    const float Widzenie = 80f, Zasieg = 40f;
    const string Plik = "plugins/data/botskin.json";
    static readonly float[] Katy = { 0, 30, -30, 60, -60, 90, -90, 135, -135, 180 };

    class Bot
    {
        public INpc Npc;
        public int Grupa;
        public float Wys = 1.6f, Hp, Obejscie;
        public DateTime NextShot, NextThink, NextCheck, NextCel, KryjDo, ObejscieDo;
        public DateTime? DiedAt;
        public Vector3 Cel, Oslona, Poprzednia;
        public bool Idzie;
    }

    readonly List<Bot> bots = new();
    readonly Random rng = new();
    DateTime nextSpawn;
    bool wlaczone = true;
    int numer;

    static object Pole(object d, string k)
    {
        if (d is IReadOnlyDictionary<string, object> a)
            return a.TryGetValue(k, out var v) ? v : null;
        if (d is IDictionary b) return b.Contains(k) ? b[k] : null;
        return null;
    }

    static IWorldObject ZnajdzBron(IWorld w) => w.Objects.FirstOrDefault(o =>
        (Pole(Pole(o.Data, "itemData"), "Name") as string)?.Trim() == Bron);

    static List<Vector3> Baza(IWorld w) => w.Objects
        .Where(o => o.Type.Contains("Spawn", StringComparison.OrdinalIgnoreCase) &&
                    Pole(o.Data, "team") is object t && Convert.ToInt32(t) == (int)Druzyna)
        .Select(o => o.Position + Vector3.UnitY).ToList();

    static Vector3 Obrot(Vector3 v, float stopnie) => Vector3.Transform(v,
        Quaternion.CreateFromAxisAngle(Vector3.UnitY, stopnie * MathF.PI / 180f));

    static Vector3 Stopy(Bot b) => b.Npc.EyePosition - Vector3.UnitY * b.Wys;

    // czy pod punktem jest ziemia (pozwala zeskoczyć do ok. 6 bloków)
    static bool Ziemia(IWorld w, Vector3 p) =>
        w.Cast(p + Vector3.UnitY, -Vector3.UnitY, 7f, 0.1f) != null;

    static bool Droga(IWorld w, Vector3 stopy, Vector3 k, out bool skok)
    {
        skok = false;
        if (w.Cast(stopy + Vector3.UnitY * 0.5f, k, 2f, 0.3f) != null)
        {
            if (w.Cast(stopy + Vector3.UnitY * 1.9f, k, 2f, 0.3f) != null) return false;
            skok = true;              // niska przeszkoda
            return true;
        }
        if (Ziemia(w, stopy + k * 1.5f)) return true;
        skok = Ziemia(w, stopy + k * 3.5f);   // dziura do przeskoczenia
        return skok;
    }

    void Idz(Bot b, Vector3 dokad, DateTime teraz)
    {
        var npc = b.Npc;
        var stopy = Stopy(b);
        var d = dokad - stopy;
        d.Y = 0;
        if (d.Length() < 1.5f) { npc.Stop(); b.Idzie = false; return; }
        d = Vector3.Normalize(d);
        if (teraz < b.ObejscieDo) d = Obrot(d, b.Obejscie);

        foreach (var kat in Katy)
        {
            var k = Obrot(d, kat);
            if (!Droga(npc.World, stopy, k, out var skok)) continue;
            if (skok && npc.Grounded) npc.Jump();
            npc.WalkTo(stopy + k * 3f);
            b.Idzie = true;
            return;
        }
        npc.Stop();
        b.Idzie = false;
    }

    static bool SzukajOslony(Bot b, Vector3 wrog, out Vector3 wynik)
    {
        var w = b.Npc.World;
        var stopy = Stopy(b);
        foreach (var r in new[] { 3f, 6f, 9f })
            for (int i = 0; i < 16; i++)
            {
                var k = Obrot(Vector3.UnitX, i * 22.5f);
                var p = stopy + k * r;
                if (!Ziemia(w, p)) continue;
                if (w.Cast(stopy + Vector3.UnitY, k, r, 0.3f) != null) continue;
                if (!w.LineOfSight(wrog, p + Vector3.UnitY * 1.2f)) { wynik = p; return true; }
            }
        wynik = stopy;
        return false;
    }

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
            player.Message($"Broń: {(ZnajdzBron(player.World) == null ? "brak" : "OK")}, " +
                           $"punkty bazy: {Baza(player.World).Count}, team: {player.Team}");
        });

        server.Update += _ =>
        {
            var teraz = DateTime.UtcNow;
            var gracze = server.Players.Where(p => p.Position != null).ToList();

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
                foreach (var w in gracze.Select(p => p.World).Distinct().ToList())
                {
                    if (bots.Count(b => b.Npc.World == w) >= Ile) continue;
                    var miejsca = Baza(w);
                    if (miejsca.Count == 0) continue;

                    int g = Enumerable.Range(0, Ile).First(n =>
                        bots.Count(b => b.Npc.World == w && b.Grupa == n) < WGrupie);
                    var skin = AvatarSkin.FromJson(File.ReadAllText(Plik));
                    var npc = w.SpawnNpc("Terrorysta " + (++numer),
                                         miejsca[g % miejsca.Count], 0f, skin, 1f, 1);
                    npc.SetTeam(Druzyna);
                    var bron = ZnajdzBron(w);
                    if (bron != null) npc.Hold(bron);
                    bots.Add(new Bot { Npc = npc, Grupa = g, Hp = (float)npc.Health,
                                       NextShot = teraz.AddSeconds(3) });
                }
            }

            foreach (var b in bots)
            {
                var npc = b.Npc;
                if (!npc.Alive) continue;
                var w = npc.World;
                var oczy = npc.EyePosition;

                if (npc.Grounded && w.Cast(oczy, -Vector3.UnitY, 5f, 0.1f) is float h && h > 0.5f)
                    b.Wys = h;

                var wrogowie = gracze
                    .Where(p => p.World == w && p.Alive &&
                                (npc.Team == null || p.Team != Druzyna) &&
                                Vector3.Distance(p.Position.Value, oczy) <= Widzenie)
                    .OrderBy(p => Vector3.DistanceSquared(p.Position.Value, oczy))
                    .ToList();
                var widoczny = wrogowie.FirstOrDefault(p =>
                    w.LineOfSight(oczy, p.Position.Value + Vector3.UnitY));
                var znany = widoczny ?? wrogowie.FirstOrDefault();

                // trafiony: szukaj osłony
                float hp = (float)npc.Health;
                if (hp < b.Hp && znany != null && teraz >= b.KryjDo &&
                    SzukajOslony(b, znany.Position.Value + Vector3.UnitY * 1.5f, out var oslona))
                {
                    b.Oslona = oslona;
                    b.KryjDo = teraz.AddSeconds(2.5);
                }
                b.Hp = hp;

                bool kryje = teraz < b.KryjDo;
                if (!kryje && widoczny != null &&
                    Vector3.Distance(oczy, widoczny.Position.Value) <= Zasieg)
                {
                    npc.Stop();
                    b.Idzie = false;
                    if (teraz < b.NextShot) continue;
                    b.NextShot = teraz.AddSeconds(Przerwa);
                    var tulow = widoczny.Position.Value + Vector3.UnitY;
                    npc.Shoot(Vector3.Normalize(tulow - oczy));
                    if (rng.NextDouble() < Celnosc) widoczny.Damage(Obrazenia, npc);
                    continue;
                }

                if (teraz < b.NextThink) continue;
                b.NextThink = teraz.AddSeconds(0.25);

                if (teraz >= b.NextCheck)    // czy utknął
                {
                    b.NextCheck = teraz.AddSeconds(1);
                    if (b.Idzie && Vector3.Distance(oczy, b.Poprzednia) < 0.5f)
                    {
                        b.Obejscie = rng.Next(2) == 0 ? 100 : -100;
                        b.ObejscieDo = teraz.AddSeconds(1.5);
                        if (npc.Grounded) npc.Jump();
                    }
                    b.Poprzednia = oczy;
                }

                var lider = bots.First(x => x.Npc.Alive && x.Npc.World == w &&
                                            x.Grupa == b.Grupa);
                Vector3 dokad;
                if (kryje) dokad = b.Oslona;
                else if (widoczny != null) dokad = widoczny.Position.Value;
                else if (lider != b)
                    dokad = Stopy(lider) + new Vector3(bots.IndexOf(b) % 2 == 0 ? 2 : -2, 0, 2);
                else if (znany != null) dokad = znany.Position.Value;
                else
                {
                    if (teraz >= b.NextCel)
                    {
                        b.NextCel = teraz.AddSeconds(5);
                        b.Cel = oczy + new Vector3(rng.Next(-25, 26), 0, rng.Next(-25, 26));
                    }
                    dokad = b.Cel;
                }
                Idz(b, dokad, teraz);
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
