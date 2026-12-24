using System;
using System.Collections.Generic;
using System.Linq;
using OpenKogama.Api;

public sealed class BotyPlugin : IPlugin
{
    // VIS 100 z mapy "Lust for rifles 1 [PVP]"
    const int Obrazenia = 25;
    const double Przerwa = 0.3;   // sekundy między strzałami
    const double Celnosc = 0.35;  // szansa trafienia

    class Bot
    {
        public INpc Npc;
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

            var gracze = server.Players.Where(p => p.World == player.World).ToList();
            var wzor = gracze[rng.Next(gracze.Count)];

            var npc = player.World.SpawnNpc("Bot " + (bots.Count + 1),
                                            player.Position, player.Yaw, wzor);
            // tymczasowo: wygląd broni to bazooka, statystyki to VIS 100
            npc.Holding = AvatarItem.Bazooka;
            bots.Add(new Bot { Npc = npc });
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
                        npc.Respawn();
                        b.DiedAt = null;
                    }
                    continue;
                }

                var cel = server.Players
                    .Where(p => p.World == npc.World && p.Alive)
                    .OrderBy(p => (p.Position - npc.EyePosition).LengthSquared())
                    .FirstOrDefault();
                if (cel == null) { npc.Stop(); continue; }

                if (!npc.World.LineOfSight(npc.EyePosition, cel.Position))
                {
                    npc.WalkTo(cel.Position);
                    continue;
                }

                npc.Stop();
                if (teraz < b.NextShot) continue;
                b.NextShot = teraz.AddSeconds(Math.Max(Przerwa, 0.5));

                npc.Aim(cel.Position - npc.EyePosition);
                npc.Shoot();
                if (rng.NextDouble() < Celnosc)
                    cel.Damage(npc, Obrazenia);
            }
        };
    }
}
