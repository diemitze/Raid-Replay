using System;
using System.Collections.Generic;
using System.IO;

namespace RaidReplay
{
    // Everything but the frames, copied on the game thread so the raid can go on while a clip is written.
    // Times stay raid times until Write knows where the first buffered chunk starts.
    internal sealed class Clip
    {
        public readonly RaidInfo Info;
        public SoundTape Sound;
        public byte[] Models;
        public Action<string,float,float> Doors, Lighting;
        readonly float to;

        public Clip(RaidInfo raid,float from,float to,string result)
        {
            this.to=to;
            Info=new RaidInfo
            {
                Clip=true,Version=raid.Version,Map=raid.Map,MapKey=raid.MapKey,Result=result,Hz=raid.Hz,LocalActor=raid.LocalActor,
                Weight=raid.Weight,Health=raid.Health,Hydration=raid.Hydration,Energy=raid.Energy,
                Actors=new List<Actor>(raid.Actors),Equipment=raid.Equipment,EquipmentSnapshot=raid.EquipmentSnapshot,
                HandProps=new Dictionary<int,string>(raid.HandProps)
            };
            foreach(var kill in raid.Kills) Info.Kills.Add(kill.Copy());
            // The first chunk can start a little before the asked time.
            foreach(var shot in raid.Shots) if(shot.Time>=from-2) Info.Shots.Add(shot.Copy());
            foreach(var f in raid.Grenades.Flights)
            {
                var copy=new Flight{Bundle=f.Bundle,Effect=f.Effect,Kind=f.Kind,Detonated=f.Detonated,EmissionSeconds=f.EmissionSeconds};
                copy.Points.AddRange(f.Points);
                Info.Grenades.Flights.Add(copy);
            }
            if(raid.Hits!=null)
            {
                Info.Hits=new HitTape(raid.LocalActor);
                foreach(var hit in raid.Hits.Events) Info.Hits.Events.Add(hit.Copy());
            }
        }

        // Keeps what falls inside the chunks and moves it so the clip starts at zero.
        void Trim(float from)
        {
            float length=to-from;
            bool Outside(float t) => t<from || t>to;
            Info.Duration=length;
            Info.Kills.RemoveAll(k=>Outside(k.Time));
            foreach(var kill in Info.Kills) kill.Time-=from;
            Info.Shots.RemoveAll(s=>Outside(s.Time));
            foreach(var shot in Info.Shots) { shot.Time-=from; shot.ImpactTime-=from; }
            Info.Shots.Sort((a,b)=>a.Time.CompareTo(b.Time));
            if(Info.Hits!=null)
            {
                Info.Hits.Events.RemoveAll(h=>Outside(h.Time));
                foreach(var hit in Info.Hits.Events) hit.Time-=from;
            }
            var flights=Info.Grenades.Flights;
            flights.RemoveAll(f=>f.Points.Count==0 || f.Start>to || f.End+f.EffectLife<=from);
            foreach(var f in flights)
            {
                var kept=new List<Flight.Sample>();
                foreach(var p in f.Points)
                {
                    if(p.Time>to) { f.Detonated=false; break; }
                    var moved=p with { Time=Math.Max(0,p.Time-from) };
                    // Everything before the clip collapses into its last position.
                    if(kept.Count>0 && moved.Time<=kept[kept.Count-1].Time) kept[kept.Count-1]=moved;
                    else kept.Add(moved);
                }
                f.Points.Clear();
                f.Points.AddRange(kept);
            }
            flights.RemoveAll(f=>f.Points.Count==0);
            if(Sound==null) return;
            Sound.Cues.RemoveAll(c=>c.Time>to || c.Time+c.Duration<=from);
            foreach(var cue in Sound.Cues)
            {
                if(cue.Time<from) { cue.Duration=Math.Max(0,cue.Duration-(from-cue.Time)); cue.Time=from; }
                cue.Time-=from;
            }
        }

        public void Write(Library lib,List<Chunk> chunks,int limit)
        {
            if(chunks.Count==0) return;
            float from=chunks[0].Start;
            Trim(from);
            string dir=lib.Folder(Info);
            if(limit>0) lib.TryTrim(limit);
            Directory.CreateDirectory(dir);
            try
            {
                if(!Library.HasRoom(dir)) throw new RecordingSpaceException(Language.Pick("Осталось мало места для записи.", "Low disk space."));
                using(var w=new BinaryWriter(File.Create(Path.Combine(dir,"frames.rr"))))
                {
                    w.Write(Codec.Packed);
                    foreach(var chunk in chunks) Blocks.Write(w,Blocks.Shift(chunk,from));
                }
                if(Models!=null) File.WriteAllBytes(Path.Combine(dir,"models.rr"),Models);
                Sound?.Save(dir);
                Info.Grenades.Save(dir);
                Info.Hits?.Save(dir);
                Doors?.Invoke(dir,from,to);
                Lighting?.Invoke(dir,from,to);
                Info.Ended=DateTime.Now;
                Library.Commit(dir,Info);
            }
            catch
            {
                try { lib.Delete(Info); } catch(IOException) { }
                throw;
            }
        }
    }
}
