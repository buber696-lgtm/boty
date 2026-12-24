using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using OpenKogama.Api;

public sealed class BotyPlugin : IPlugin
{
    // VIS 100
    const int Obrazenia = 25;
    const double Przerwa = 0.5;
    const double Celnosc = 0.35;

    class Bot
    {
        public INpc Npc;
        public Vector3 Start;
        public DateTime NextShot = DateTime.UtcNow.AddSeconds(3);
        public DateTime? DiedAt;
    }

    readonly List<Bot> bots = new();
    readonly Random rng = new();

    public void Load(IServer server)
    {
        server.AddCommand("bot", (player, args) =>
        {
            if (!player.IsAdmin) return;
            if (player.Position == null || player.Yaw == null) return;

            var gracze = server.Players.Where(p => p.World == player.World).ToList();
            var wzor = gracze[rng.Next(gracze.Count)];
            Vector3 start = player.Position.Value;

            var npc = player.World.SpawnNpc("Bot " + (bots.Count + 1),
                                            start, player.Yaw.Value, wzor);
            npc.Holding = AvatarItem.Bazooka.ToString();
            bots.Add(new Bot { Npc = npc, Start = start });
        });

        server.AddCommand("botclear", (player, args) =>
        {
            if (!player.IsAdmin) return;
            foreach (var b in bots) b.Npc.Remove();
            bots.Clear();
        });

        server.Update += _ =>
        {
            var teraz = DateTime.UtcNow;
            foreach (var b in bots)
            {
                var npc = b.Npc;
                if (!npc.Alive)
                {
                    b.DiedAt ??= teraz;
                    if ((teraz - b.DiedAt.Value).TotalSeconds > 5)
                    {
                        npc.Respawn(b.Start);
                        b.DiedAt = null;
                    }
                    continue;
                }

                Vector3 oczy = npc.EyePosition;
                var cel = server.Players
                    .Where(p => p.World == npc.World && p.Alive && p.Position != null)
                    .OrderBy(p => Vector3.DistanceSquared(p.Position.Value, oczy))
                    .FirstOrDefault();
                if (cel == null) { npc.Stop(); continue; }

                Vector3 pozycja = cel.Position.Value;
                if (!npc.World.LineOfSight(oczy, pozycja))
                {
                    npc.WalkTo(pozycja);
                    continue;
                }

                npc.Stop();
                if (teraz < b.NextShot) continue;
                b.NextShot = teraz.AddSeconds(Przerwa);

                npc.Shoot(Vector3.Normalize(pozycja - oczy));
                if (rng.NextDouble() < Celnosc)
                    cel.Damage(npc, Obrazenia);
            }
        };
    }
}
