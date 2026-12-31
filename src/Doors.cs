using System;
using System.Collections.Generic;
using System.IO;
using EFT.Interactive;
using UnityEngine;

namespace RaidReplay
{
    // Only the visual transform of an existing door is animated. Do not send
    // unlock/interact commands, invoke switches, or change any game-world state.
    internal sealed class DoorTape
    {
        internal struct Key
        {
            public float Time;
            public Vector3 Position;
            public Quaternion Rotation;
        }
        sealed class Track
        {
            public Transform Target;
            public float Polled, Moved=-10;
            public readonly List<Key> Keys=new List<Key>();
        }
        readonly Dictionary<string,Track> tracks=new Dictionary<string,Track>();
        const int Limit=300000;
        int total, turn;
        float last=-1;
        public int Count=>tracks.Count;
        public static string Id(Door door)
        {
            if(!door || string.IsNullOrEmpty(door.Id) || door.Id.Length>256)return null;
            return door.gameObject.scene.name+"/"+door.Id;
        }
        public void Add(string id,Transform t)
        {
            if(id==null || !t || tracks.ContainsKey(id) || tracks.Count>=8192)return;
            tracks.Add(id,new Track{Target=t});
        }
        public static DoorTape Capture()
        {
            var result=new DoorTape();
            foreach(var scene in LocationScene.LoadedScenes)
                if(scene && scene.WorldInteractiveObjects!=null)
                    foreach(var obj in scene.WorldInteractiveObjects)
                        if(obj?.TryCast<Door>() is { } door && door) result.Add(Id(door),door.transform);
            return result;
        }
        public void Sample(float now)
        {
            if(now-last<.042f || total>=Limit-1)return;
            turn=(turn+1)&3;
            int n=0;
            foreach(var tr in tracks.Values)
            {
                // A still door is read every fourth sample, a moving one every time.
                bool skip=(n++&3)!=turn && tr.Keys.Count>0 && now-tr.Moved>2;
                if(skip || !tr.Target)continue;
                float polled=tr.Polled;
                tr.Polled=now;
                var pose=new Key{Time=now,Position=tr.Target.localPosition,Rotation=tr.Target.localRotation};
                var keys=tr.Keys;
                if(keys.Count!=0)
                {
                    var before=keys[keys.Count-1];
                    if((before.Position-pose.Position).sqrMagnitude<.000001f &&
                        Mathf.Abs(Quaternion.Dot(before.Rotation,pose.Rotation))>.999999f)continue;
                    tr.Moved=now;
                    if(before.Time<polled)
                    {
                        before.Time=polled;
                        keys.Add(before);
                        total++;
                    }
                }
                keys.Add(pose);
                if(++total>=Limit-1)break;
            }
            last=now;
        }
        // Copies the keys so a clip can be written while the doors keep moving.
        public Action<string,float,float> Snapshot()
        {
            var copy=new DoorTape();
            foreach(var pair in tracks)
            {
                var track=new Track();
                track.Keys.AddRange(pair.Value.Keys);
                copy.tracks.Add(pair.Key,track);
            }
            return (dir,from,to)=>
            {
                foreach(var track in copy.tracks.Values)
                {
                    var keys=track.Keys;
                    int first=keys.FindLastIndex(k=>k.Time<=from);
                    if(first>0)keys.RemoveRange(0,first);
                    keys.RemoveAll(k=>k.Time>to);
                    for(int i=0;i<keys.Count;i++)
                    {
                        var key=keys[i];
                        key.Time=Math.Max(0,key.Time-from);
                        keys[i]=key;
                    }
                }
                copy.Save(dir);
            };
        }
        public void Save(string dir)
        {
            using(var w=new BinaryWriter(File.Create(Path.Combine(dir,"doors.rr"))))
            {
                w.Write(Codec.Magic);w.Write(tracks.Count);
                foreach(var pair in tracks)
                {
                    w.Write(pair.Key);w.Write(pair.Value.Keys.Count);
                    foreach(var key in pair.Value.Keys)
                    {
                        w.Write(key.Time);Codec.Put(w,key.Position);
                        w.Write(key.Rotation.x);w.Write(key.Rotation.y);
                        w.Write(key.Rotation.z);w.Write(key.Rotation.w);
                    }
                }
            }
        }
        public static DoorTape Load(string dir,Dictionary<string,Transform> available)
        {
            var tape=new DoorTape();
            var path=Path.Combine(dir,"doors.rr");
            if(!File.Exists(path))return tape;
            if(new FileInfo(path).Length>16*1024*1024)throw new InvalidDataException();
            using(var r=new BinaryReader(File.OpenRead(path)))
            {
                if(r.ReadInt32()!=Codec.Magic)throw new InvalidDataException();
                int count=Codec.Count(r.ReadInt32(),8192);
                for(int j=0;j<count;j++)
                {
                    string id=r.ReadString();
                    int n=Codec.Count(r.ReadInt32(),Limit-tape.total);
                    tape.total+=n;
                    var tr=new Track();
                    float previous=-1;
                    for(int i=0;i<n;i++)
                    {
                        float at=r.ReadSingle();
                        var pos=Codec.Get(r);
                        var q=new Quaternion(r.ReadSingle(),r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
                        if(!(at>=0 && at>previous && at<86500 && Mathf.Abs(Quaternion.Dot(q,q)-1)<.01f))throw new InvalidDataException();
                        previous=at;
                        tr.Keys.Add(new Key{Time=at,Position=pos,Rotation=q});
                    }
                    if(n>0 && available.TryGetValue(id,out tr.Target) && tr.Target)tape.tracks.Add(id,tr);
                }
            }
            tape.Apply(0);
            return tape;
        }
        public void Apply(float now)
        {
            if(now==last)return;
            foreach(var tr in tracks.Values)
            {
                if(!tr.Target || (tr.Keys.Count==1 && last>=0))continue;
                var keys=tr.Keys;
                int low=0,high=keys.Count;
                while(low+1<high)
                {
                    int mid=(low+high)/2;
                    if(keys[mid].Time<=now)low=mid;else high=mid;
                }
                var a=keys[low];
                var b=high==keys.Count?a:keys[high];
                float mix=b.Time==a.Time ? 0 : Mathf.InverseLerp(a.Time,b.Time,now);
                tr.Target.localPosition=Vector3.Lerp(a.Position,b.Position,mix);
                tr.Target.localRotation=Quaternion.Slerp(a.Rotation,b.Rotation,mix);
            }
            last=now;
        }
    }
}
