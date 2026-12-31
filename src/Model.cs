using System;
using System.Collections.Generic;
using UnityEngine;

namespace RaidReplay
{
    internal sealed class RaidInfo
    {
        public int Version = 1;
        public string Id = Guid.NewGuid().ToString("N");
        [System.Text.Json.Serialization.JsonIgnore] public bool Favorite;
        public string Map = "", MapKey = "", Result = "ДЕЗЕРТИР";
        public DateTime Ended = DateTime.Now;
        public int Hz = 30, LocalActor;
        public float Duration;
        public float Weight = -1;
        public string Health, Hydration, Energy;
        public List<Actor> Actors = new List<Actor>();
        public List<Gear> Equipment = new List<Gear>();
        public byte[] EquipmentSnapshot;
        public List<Kill> Kills = new List<Kill>();
        // Only temporary items (no equipment slot). Older archives omit these.
        public Dictionary<int,string> HandProps = new();
        [System.Text.Json.Serialization.JsonIgnore] public readonly GrenadeTape Grenades = new();
        [System.Text.Json.Serialization.JsonIgnore] public HitTape Hits;
        [System.Text.Json.Serialization.JsonIgnore] public List<Shot> Shots = new List<Shot>();
    }

    internal sealed class Actor
    {
        public string Name = "", Side = "";
        public int Level;
    }

    internal sealed class Gear
    {
        public string Slot = "", Name = "", Template = "", Details = "";
        public int Width, Height, Grid = -1, X, Y, Special = -1;
        public bool Rotated;
        public List<GearGrid> Grids;
        public int Count = 1, ModelId = -1;
        public List<Gear> Children = new List<Gear>();
    }

    internal sealed class GearGrid
    {
        public int Width, Height;
    }

    internal sealed class Kill
    {
        public string Name = "", Side = "", BodyPart = "", Weapon = "", Ammo = "";
        public string WeaponId, AmmoId;
        public int Level;
        public float Distance, Time;
        internal Kill Copy() => (Kill)MemberwiseClone();
    }

    internal sealed class Shot
    {
        public int Actor = -1;
        public float Time;
        public Vector3[] Points;
    }

    internal sealed class Frame
    {
        public float Time;
        public List<Pose> Poses = new List<Pose>();
    }

    internal sealed class Pose
    {
        public int Actor;
        public bool Alive, HandsBusy;
        public float Stance = -1;
        public bool Prone, Sprint, Imitation;
        public float Fov = 60f;
        public Vector3 Position, Eye;
        public Quaternion Rotation, Look;
        public Vector3[] Joints;
        public int ModelId = -1;
        public Vector3[] BonePositions;
        public Quaternion[] BoneRotations;
    }
}
