using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;

namespace RaidReplay
{
    internal static partial class TapeChecks
    {
        static void ArchiveChecks(string root)
        {
            var swipe = new TabTransition();
            Check(!swipe.Active && swipe.Offset == 0, "No swipe on initial open");
            Check(swipe.Blur.Count == 1, "No extra drawing at rest");
            swipe.Start(Page.History, Page.Hits, 10);
            Check(swipe.Blur.Count == 1, "No blur at the start of a swipe");
            Check(swipe.Offset == 1 && swipe.Marker == 0, "Start with old page and tab marker visible");
            swipe.Advance(10.5);
            Check(swipe.Active && swipe.Offset > .5f && swipe.Offset < 1 && swipe.Marker > 0,
                "A long first frame cannot skip the swipe or the tab marker");
            float marker = swipe.Marker;
            float offset = swipe.Offset;
            float blur = swipe.Blur.Strength;
            swipe.Start(Page.Hits, Page.History, 10.5);
            Check(blur > 0 && blur < 1 && Math.Abs(blur - swipe.Blur.Strength) < .001,
                "Changing direction preserves blur intensity");
            Check(Math.Abs(swipe.Marker - marker) < .001 && Math.Abs(swipe.Offset - (offset - 1)) < .001,
                "Reversal keeps both panels and the tab marker in place");
            for (int i = 1; i <= 20; i++) swipe.Advance(10.5 + .01*i);
            Check(!swipe.Active && swipe.Offset == 0 && swipe.Marker == 0, "Reversal finishes");
            swipe.Start(Page.Gear, Page.Gear, 12);
            Check(!swipe.Active && swipe.Blur.Count == 1, "Same page stays sharp");
            swipe.Start(Page.Gear, Page.History, 0);
            for (int ms = 1; ms <= 160; ms++)
            {
                float previous = swipe.Blur.Strength;
                swipe.Advance(ms / 1000d);
                var kernel = swipe.Blur;
                Check(ms <= 80 ? kernel.Strength >= previous : kernel.Strength <= previous,
                    "Blur follows swipe speed");
                if (ms == 80)
                    Check(kernel.Count == 15 && kernel.GlyphAlpha(0) < .21f, "Visible blur on fine text");
                float center = 1, bias = 0, variance = 0;
                for (int tap = 1; tap < kernel.Count; tap++)
                {
                    float a = kernel.OverlayAlpha(tap);
                    int dx = SwipeBlur.Shift(tap);
                    Check(a > 0 && a < 1 && Math.Abs(dx) == (tap + 1) / 2, "Continuous blur footprint");
                    center *= 1 - a;
                    bias = bias * (1 - a) + dx * a;
                    variance = variance * (1 - a) + dx * dx * a;
                }
                Check(Math.Abs(bias) < .0001 && center > .12f && center <= 1, "Centered blur");
                if (ms == 80)
                    Check(variance > 10 && center < .14f, "At peak, spread detail over more than three pixels RMS");
                if (ms >= 40 && ms <= 120)
                    Check(variance > 6 && kernel.GlyphAlpha(0) < .26f, "Visible throughout the fast half of the swipe");
            }
            Check(swipe.Blur.Count == 1 && swipe.Blur.Strength == 0, "No blur after swipe");
            foreach (int width in new[] { 1365, 1904, 1920, 2560, 3440, 3840 })
            foreach (int direction in new[] { -1, 1 })
            {
                var from = direction > 0 ? Page.History : Page.Hits;
                swipe.Start(from, Page.Gear, 0);
                for (int ms = 0; ms <= 180; ms++)
                {
                    swipe.Advance(ms / 1000d);
                    if (ms == 80) Check(Math.Abs(swipe.Marker - ((int)from + 1) * .5f) < .01f,
                        "Tab marker moves with both pages");
                    if (!swipe.Active) continue;
                    int x = (int)Math.Round(width * swipe.Offset);
                    int oldX = swipe.OutgoingX(x, width);
                    Check(x * direction >= 0 && oldX * direction <= 0 &&
                        x - oldX == direction * width, "Swipe covers screen without gaps");
                }
                Check(!swipe.Active && swipe.Offset == 0 && swipe.Marker == 1, "Swipe finishes on selected tab");
            }
            Check(TabTransition.Fade(0) == 0 && TabTransition.Fade(.09) == .5f &&
                TabTransition.Fade(.181) == 1 && TabTransition.Fade(3) == 1, "Watch fade and black hold");
            string path=Path.Combine(root,"replay.cfg");
            File.WriteAllText(path,"[Запись]\nВключить = false\nЧастота = 60\nДальние анимации = false\n");
            ReplaySettings Read()
            {
                var file=new ConfigFile(path,false);
                var config=RecordingConfig.Bind(file);
                Check(!config.Distant.Value && config.Hz.Definition.Section=="Recording" &&
                    config.Hz.Definition.Key=="Frame rate" && config.Record.Definition.Key=="Enable recording" &&
                    !System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(path),"[а-яА-ЯёЁ]"),"English BepInEx configuration");
                return new ReplaySettings(file,config.Record,config.Hz);
            }
            Language.Update("ru");
            var options=Read();
            Check(options.RecordingHz==0 && options.Hz.Value==60,"Existing recording switch and rate");
            Check(!options.AutoClean.Value && options.Zoom.Value==100,"No cleanup or zoom by default");
            Check(options.TrailSeconds(false)==.07f && options.TrailSeconds(true)==2.8f,"Default trails");
            options.Record.Value=true;
            options.AutoClean.Value=true;
            options.Limit.Value=3;
            options.Zoom.Value=110;
            options.TacticalPaths.Value=false;
            options.NormalPaths.Value=true;
            Language.Update("en");
            options=Read();
            Language.Update("ru");
            Check(options.RecordingHz==60 && options.AutoClean.Value && options.Limit.Value==3 &&
                options.Zoom.Value==110 && options.TrailSeconds(false)==2.8f &&
                options.TrailSeconds(true)==.07f,"Settings persist independently");
            options.Limit.Value=0;
            options.Zoom.Value=900;
            Check(options.Limit.Value==1 && options.Zoom.Value==ReplaySettings.MaxZoom,"Settings bounds");

            string archive=Path.Combine(root,"favorites");
            Library Open() => new Library(archive,Console.WriteLine);
            var lib=Open();
            RaidInfo New(int day)
            {
                var item=new RaidInfo{Ended=new DateTime(2026,1,day),Actors={new Actor()}};
                string dir=lib.Folder(item);
                Directory.CreateDirectory(dir);
                Library.Commit(dir,item);
                return item;
            }
            var favorite=New(1);
            string metadata=Path.Combine(lib.Folder(favorite),"raid.json");
            var before=File.ReadAllText(metadata);
            var third=New(4);
            var first=New(2);
            var second=New(3);
            Check(lib.All().TrueForAll(r=>!r.Favorite),"Existing recordings default to regular");
            lib.SetFavorite(favorite,true);
            lib=Open();
            Check(lib.All().Find(r=>r.Id==favorite.Id).Favorite && before==File.ReadAllText(metadata),
                "Favorite persisted without rewriting recording");
            var foreign=new Library(Path.Combine(root,"another-profile"),Console.WriteLine);
            Directory.CreateDirectory(foreign.Folder(first));
            Library.Commit(foreign.Folder(first),first);
            string incomplete=lib.Folder(new RaidInfo());
            Directory.CreateDirectory(incomplete);
            string partial=Path.Combine(incomplete,"frames.rr");
            File.WriteAllText(partial,"unfinished");
            Check(lib.TrimForNext(0)==0 && lib.TrimForNext(4)==0,"Off and below limit");
            var frames=Path.Combine(lib.Folder(first),"frames.rr");
            File.WriteAllText(frames,"test");
            using(File.Open(Path.Combine(lib.Folder(first),"shots.rr"),FileMode.Open,FileAccess.Read,FileShare.None))
            {
                try { lib.TrimForNext(3); throw new Exception("Locked raid removed"); }
                catch(IOException) { Check(File.Exists(frames) && lib.All().Count==4,"Locked oldest preserved"); }
            }
            Check(lib.TrimForNext(3)==1 && !Directory.Exists(lib.Folder(first)) &&
                foreign.All().Count==1 && File.Exists(partial),"At limit only oldest regular in this profile removed");
            var last=New(5);
            Check(lib.TrimForNext(2)==2 && lib.All().Count==2 && File.Exists(metadata) &&
                Directory.Exists(lib.Folder(last)),"Lowered limit reserves exactly one slot");
            Check(lib.TrimForNext(1)==1 && lib.TrimForNext(1)==0 && lib.All()[0].Favorite,
                "Limit one and all favorites");
            lib.SetFavorite(favorite,false);
            Check(!Open().All()[0].Favorite && lib.TrimForNext(1)==1,"Unstarred item eligible");
            var kept=New(7);
            lib.SetFavorite(kept,true);
            New(8);
            var confirmed=lib.All().ToArray();
            var later=New(9);
            foreach(var item in confirmed)lib.Delete(item);
            Check(!Directory.Exists(lib.Folder(kept)) && lib.All().Count==1 && lib.All()[0].Id==later.Id &&
                foreign.All().Count==1 && File.Exists(partial),"Explicit deletion includes stars and only confirmed items");
            Invalid(()=>lib.SetFavorite(new RaidInfo{Id=".."},true),"Unsafe favorite path");
            Console.WriteLine("PASS • profile isolation, favorite markers, cleanup, confirmation scope, stored settings and both trail modes");

            Check(LabCylinders.IsCylinder("INTERACTIVE_Gas_Cylinder_01_Red_A (12)") &&
                LabCylinders.IsCylinder("INTERACTIVE_Fire_Extinguisher_Attached") &&
                !LabCylinders.IsCylinder("Explosion_Damage") && !LabCylinders.IsCylinder("Loot"),"Lab mesh allowlist");
            var pivot=Point(20,40,-300);
            var other=Point(20,40,-300.1f);
            var shots=new List<Shot> { new Shot{Time=1,Points=new[]{other,pivot}} };
            Check(float.IsPositiveInfinity(LabCylinders.BurstTime(pivot,shots)),"Hit alone keeps cylinder visible");
            shots.Add(new Shot{Time=2,Points=new[]{Point(20.0001f,40,-300),other}});
            shots.Add(new Shot{Time=2.1f,Points=new[]{pivot,other}});
            Check(LabCylinders.BurstTime(pivot,shots)==2,"First fragment marks disappearance");
            Console.WriteLine("PASS • Lab cylinders, extinguishers, incoming hit and first fragment");
        }
    }
}
