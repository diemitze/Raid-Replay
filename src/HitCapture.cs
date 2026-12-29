using System;
using Comfort.Common;
using EFT;
using EFT.Ballistics;
using EFT.HealthSystem;
using EFT.InventoryLogic;
using HarmonyLib;
using UnityEngine;

namespace RaidReplay
{
    internal sealed partial class RaidCapture
    {
        bool hitsEnabled;

        void InstallHits()
        {
            try
            {
                var method = AccessTools.DeclaredMethod(typeof(Player), nameof(Player.ApplyDamageInfo),
                    new[] { typeof(DamageInfo), typeof(EBodyPart), typeof(EBodyPartColliderType), typeof(float) });
                hooks.Patch(method, prefix: new HarmonyMethod(typeof(RaidCapture), nameof(BeforeHit)),
                    postfix: new HarmonyMethod(typeof(RaidCapture), nameof(AfterHit)));
                hitsEnabled = true;
            }
            catch (Exception ex) { Report("нет записи попаданий", ex); }
        }

        // Harmony keeps this private to a single call, even for multiple pellets in one frame.
        sealed class PendingHit
        {
            public HitTape Tape;
            public HitRecord Hit;
            public IHealthController Health;
            public float[] Before;
        }

        static float[] ReadHealth(IHealthController health)
        {
            var values = new float[HitRecord.Parts];
            for (int i = 0; i < values.Length; i++)
                values[i] = health.GetBodyPartHealth((EBodyPart)i, false).Current;
            return values;
        }

        // Observe the outer hit once, after armor and before HP is distributed.
        // Health ticks and the secondary damage on other parts are not new hits.
        static void BeforeHit(Player __instance, DamageInfo __0, EBodyPart __1, out PendingHit __state)
        {
            __state = null;
            var c = current;
            if (c?.info?.Hits == null || !__instance || __0 == null || (uint)__1 >= HitRecord.Parts) return;
            try
            {
                HitKind kind;
                switch (__0.DamageType)
                {
                    case EDamageType.Bullet: case EDamageType.Blunt: case EDamageType.Btr:
                    case EDamageType.Sniper: case EDamageType.SniperBlackDivision: case EDamageType.MachineGunner:
                        kind = HitKind.Bullet; break;
                    case EDamageType.GrenadeFragment: kind = HitKind.Fragment; break;
                    case EDamageType.Melee: kind = HitKind.Strike; break;
                    case EDamageType.Explosion: case EDamageType.ThermobaricExplosion:
                        kind = HitKind.Blast; break;
                    default: return;
                }
                var shooter = __0.Player;
                if (__instance.ProfileId != c.ownId && shooter?.iPlayer?.ProfileId != c.ownId) return;
                var health = __instance.HealthController;
                if (health == null || !health.IsAlive) return;
                var rig = c.Identify(__instance);
                if (rig.Dead) return;
                var record = new HitRecord {
                    Victim = rig.Index, Part = (int)__1, Time = c.Elapsed, Kind = kind
                };
                try
                {
                    if (shooter?.iPlayer?.ProfileId is string id && c.actors.TryGetValue(id, out var source))
                        record.ShooterActor = source.Index;
                    if (rig.Index == c.info.LocalActor) record.Shooter = shooter?.Nickname;
                }
                catch (Exception ex) { c.Report("имя стрелка", ex); }
                if (kind == HitKind.Bullet)
                {
                    try
                    {
                        record.AmmoId = __0.SourceId;
                        ReadAmmo(record);
                    }
                    catch (Exception ex) { c.Report("патрон", ex); }
                }
                var point = __0.HitPoint;
                if ((point - __instance.Position).sqrMagnitude < 16 && point.sqrMagnitude > 0)
                    record.Point = point;
                if (kind is HitKind.Bullet or HitKind.Fragment)
                {
                    var direction = __0.Direction;
                    if (direction.sqrMagnitude is > .000001f and < 1e12f)
                        record.Direction = direction.normalized;
                }
                try
                {
                    // Snapshot now, before a lethal hit can replace the rig with the ragdoll.
                    c.RefreshModel(__instance, rig, record.Time);
                    var pose = rig.Read(__instance, false);
                    c.fillPose(pose);
                    if (pose.ModelId >= 0 && pose.BonePositions?.Length >= 29) record.Pose = pose;
                }
                catch (Exception ex) { c.Report("поза при попадании", ex); }
                __state = new PendingHit { Tape = c.info.Hits, Hit = record, Health = health };
                __state.Before = ReadHealth(health);
            }
            catch (Exception ex) { c.Report("попадание", ex); }
        }

        static void AfterHit(PendingHit __state, bool __runOriginal)
        {
            var c = current;
            if (!__runOriginal || __state == null || c?.info?.Hits != __state.Tape) return;
            var hit = __state.Hit;
            try
            {
                hit.Lethal = !__state.Health.IsAlive;
                hit.Measure(__state.Before, ReadHealth(__state.Health));
            }
            catch (Exception ex) { c.Report("распределение урона", ex); }
            if (__state.Tape.Events.Count < HitTape.Limit) __state.Tape.Events.Add(hit);
            else if (c.reported.Add("лимит попаданий")) Plugin.Log.LogWarning("Достигнут лимит записи попаданий");
        }

        // Save the raid's ammo template values. The user can change mods before playback.
        static void ReadAmmo(HitRecord hit)
        {
            string id = hit.AmmoId;
            if (string.IsNullOrWhiteSpace(id)) return;
            var templates = Singleton<ItemFactory>.Instantiated ? Singleton<ItemFactory>.Instance?.ItemTemplates : null;
            if (templates != null && MongoID.TryParse(id, out var key) && templates.TryGetValue(key, out var item) &&
                item?.TryCast<AmmoTemplate>() is { } template)
            {
                hit.BaseDamage = template.Damage;
                hit.Penetration = template.PenetrationPower;
                hit.Ammo = template._name;
            }
            hit.Ammo = ItemText.Name(id, hit.Ammo);
        }
    }
}
