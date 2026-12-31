using System;
using System.IO;
using System.Reflection;

// Metadata and binary format only. Never invoke RenderSettings outside Unity.
internal static class FilmLightingChecks
{
    internal static void Run(Assembly mod)
    {
        string directory=Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory,"light-"+Guid.NewGuid().ToString("N"))).FullName;
        string file=Path.Combine(directory,"lighting.rr");
        var type=mod.GetType("RaidReplay.FilmLighting",true);
        object Load()=>type.GetMethod("Load").Invoke(null,new object[]{directory});
        void Reject(byte[] data)
        {
            File.WriteAllBytes(file,data);
            try{Load();throw new Exception("Invalid light sample accepted");}
            catch(TargetInvocationException ex) when(ex.InnerException is InvalidDataException or EndOfStreamException){}
        }
        try
        {
            if(Load()!=null)throw new Exception("Legacy raid needs lighting data");
            using(var output=new BinaryWriter(File.Create(file)))
            {
                output.Write(0x314C5252);
                output.Write(2);
                for(int i=0;i<2;++i)
                {
                    output.Write(i*5f);output.Write((byte)1);output.Write(.9f);
                    for(int j=0;j<9;++j)output.Write(.5f);
                    output.Write(true);output.Write((byte)1);
                    for(int j=0;j<3;++j)output.Write(.4f);
                    output.Write(.01f);output.Write(120f);output.Write(550f);
                    output.Write(true);
                    for(int j=0;j<3;++j)output.Write(1f);
                    output.Write(1.25f);output.Write(.8f);output.Write((byte)2);
                    output.Write(0f);output.Write(0f);output.Write(0f);output.Write(1f);
                }
            }
            var good=File.ReadAllBytes(file);
            var track=Load();
            if((int)type.GetProperty("Count").GetValue(track)!=2)throw new Exception("Lost lighting sample");
            File.Delete(file);
            type.GetMethod("Save").Invoke(track,new object[]{directory});
            if(!File.ReadAllBytes(file).AsSpan().SequenceEqual(good))throw new Exception("Changed lighting data");
            Reject(good[..^1]);
            Reject([..good,1]);
            Reject([..good[..8],..BitConverter.GetBytes(float.NaN),..good[12..]]);
            Reject([..good[..^4],0,0,0,0]);
            Reject([..good[..(8+(good.Length-8)/2)],..good[8..(8+(good.Length-8)/2)]]);
            Console.WriteLine("PASS • FilmMaker lighting file, legacy, malformed data, duplicate times and quaternions");
        }
        finally{File.Delete(file);Directory.Delete(directory);}
    }
}
