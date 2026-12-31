using System;
using System.IO;
using UnityEngine;

namespace RaidReplay
{
    internal static partial class Codec
    {
        internal const int MotionMagic=0x32505252; // RRP2
        const int MotionTag=127, MaxMotionBytes=1536;
        const byte Bot=1, Imitation=2, Hands=4, Item=8, Prop=16, Commands=32, Idle=64;

        static void ValidateCommands(MotionFrame motion)
        {
            uint bits=motion.Triggers|motion.Resets;
            if((bits>>AnimatorNames.HandTriggers.Length)!=0 || (motion.Triggers&motion.Resets)!=0 ||
               ((bits!=0 || motion.HandsIdle) && (!motion.Commands || motion.Hands==null)))
                throw new InvalidDataException("Item commands");
        }

        static void WriteMotion(BinaryWriter w,Pose pose)
        {
            if(!pose.Alive || pose.Joints?.Length!=18) throw new InvalidDataException("Motion header");
            var f=pose.Motion;
            w.Write((byte)(MotionTag | (pose.HandsBusy ? 128 : 0)));
            long sizeAt=w.BaseStream.Position;
            w.Write((ushort)0);
            ValidateCommands(f);
            w.Write((byte)((f.Commands?Commands:0)|(f.HandsIdle?Idle:0)|(f.Bot?Bot:0)|(f.Imitation?Imitation:0)|(f.Hands!=null?Hands:0)|
                (f.Weapon.HasValue?Item:0)|(f.Prop.HasValue?Prop:0)));
            // Keep the two mount points even if EFT has culled the held model.
            Rel(w,pose.Joints[16],pose.Position);
            Rel(w,pose.Joints[17],pose.Position);
            void Anchor(ItemAnchor? anchor)
            {
                if(anchor is not { } a)return;
                Rel(w,a.Position,pose.Position);
                Put(w,a.Rotation);
            }
            Anchor(f.Weapon);
            Anchor(f.Prop);
            WriteInput(w,f.Body,false);
            if(f.Hands!=null)WriteInput(w,f.Hands,true);
            if(f.Commands && f.Hands!=null)
            {
                w.Write7BitEncodedInt((int)f.Triggers);
                w.Write7BitEncodedInt((int)f.Resets);
            }
            long end=w.BaseStream.Position;
            w.BaseStream.Position=sizeAt;
            w.Write((ushort)Count((int)(end-sizeAt-2),MaxMotionBytes));
            w.BaseStream.Position=end;
        }
        static void WriteInput(BinaryWriter w,AnimatorInput input,bool hands)
        {
            if(input.Flags >= (1UL<<(hands ? AnimatorNames.HandBools.Length : AnimatorNames.FlagCount)))
                throw new InvalidDataException("Animator flags");
            ulong mask=ulong.MaxValue;
            if(hands)
            {
                w.Write(input.Flags);
                // Most item-specific fields are absent. A zero is restored
                // explicitly each sample, including after switching items.
                mask=0;
                for(int i=0;i<input.Values.Length;i++)if(input.Values[i]!=0)mask|=1UL<<i;
                for(int i=0;i<input.Integers.Length;i++)if(input.Integers[i]!=0)mask|=1UL<<(i+input.Values.Length);
                w.Write7BitEncodedInt64((long)mask);
            }
            else w.Write((uint)input.Flags);
            if(!(input.Rate is >0 and <=8))throw new InvalidDataException("Animator speed");
            w.Write((Half)Math.Max(.0001f,input.Rate));
            for(int i=0;i<input.Values.Length;i++)
            {
                if((mask&(1UL<<i))==0)continue;
                float v=input.Values[i];
                if (!float.IsFinite(v)) throw new InvalidDataException("Animator value");
                w.Write((Half)Math.Clamp(v,-65504,65504));
            }
            for(int i=0;i<input.Integers.Length;i++)
                if((mask&(1UL<<(i+input.Values.Length)))!=0)w.Write7BitEncodedInt(input.Integers[i]);
            int limit=hands ? AnimatorNames.HandLayers.Length : AnimatorNames.Layers.Length;
            w.Write((byte)Count(input.Layers.Length,limit));
            byte Unit(float x)=>(byte)Math.Clamp(MathF.Round(x*255),0,255);
            int prev=-1;
            foreach(var s in input.Layers)
            {
                if(s.Id<=prev || s.Id>=limit || !(MathF.Abs(s.Phase)<100000) || !(MathF.Abs(s.NextPhase)<100000) ||
                    !float.IsFinite(s.Weight) || !float.IsFinite(s.Mix) || s.State==0 && s.Next!=0)
                    throw new InvalidDataException("Animator layer");
                prev=s.Id;
                w.Write((byte)(s.Id | (s.Next!=0?128:s.State==0?64:0)));
                w.Write(Unit(s.Weight));
                if(s.State==0)continue;
                w.Write(s.State);
                w.Write(s.Phase);
                if(s.Next==0)continue;
                w.Write(s.Next);
                w.Write(s.NextPhase);
                w.Write(Unit(s.Mix));
            }
        }

        static long MotionEnd(BinaryReader r)
        {
            int length=Count(r.ReadUInt16(),MaxMotionBytes);
            long end=r.BaseStream.Position+length;
            if(length<13 || end>r.BaseStream.Length)throw new InvalidDataException("Motion size");
            return end;
        }

        static void ReadMotion(BinaryReader r,Pose pose)
        {
            if(!pose.Alive) throw new InvalidDataException("Dead actor control input");
            long end=MotionEnd(r);
            int flags=Count(r.ReadByte(),127);
            var f=pose.Motion=new MotionFrame{Commands=(flags&Commands)!=0,HandsIdle=(flags&Idle)!=0,Bot=(flags&Bot)!=0,Imitation=(flags&Imitation)!=0};
            pose.Joints=new Vector3[18];
            pose.Joints[16]=Rel(r,pose.Position);
            pose.Joints[17]=Rel(r,pose.Position);
            ItemAnchor Anchor()=>new(Rel(r,pose.Position),Rotation(r));
            if((flags&Item)!=0)f.Weapon=Anchor();
            if((flags&Prop)!=0)f.Prop=Anchor();
            ReadInput(r,f.Body,false);
            if((flags&Hands)!=0)ReadInput(r,f.Hands=new AnimatorInput(true),true);
            if(f.Commands && f.Hands!=null)
            {
                try
                {
                    f.Triggers=(uint)r.Read7BitEncodedInt();
                    f.Resets=(uint)r.Read7BitEncodedInt();
                }
                catch(FormatException e){throw new InvalidDataException("Item commands",e);}
            }
            ValidateCommands(f);
            if(r.BaseStream.Position!=end)throw new InvalidDataException("Motion boundary");
            pose.Sprint=f.Has(Switch.Sprint);
            pose.Prone=f.Has(Switch.Prone);
            pose.Imitation=f.Imitation;
            pose.Stance=Math.Clamp(f[Axis.Level],0,1);
            pose.BonePositions=Array.Empty<Vector3>();
            pose.BoneRotations=Array.Empty<Quaternion>();
        }

        static void ReadInput(BinaryReader r,AnimatorInput input,bool hands)
        {
            input.Flags=hands ? r.ReadUInt64():r.ReadUInt32();
            if(input.Flags >= (1UL<<(hands ? AnimatorNames.HandBools.Length : AnimatorNames.FlagCount)))
                throw new InvalidDataException("Animator flags");
            ulong mask=ulong.MaxValue;
            if(hands)
            {
                try { mask=(ulong)r.Read7BitEncodedInt64(); }
                catch(FormatException e){throw new InvalidDataException("Animator fields",e);}
                if(mask>=(1UL<<(input.Values.Length+input.Integers.Length)))throw new InvalidDataException("Animator fields");
            }
            input.Rate=(float)r.ReadHalf();
            if(!(input.Rate is >0 and <=8))throw new InvalidDataException("Animator speed");
            for(int i=0;i<input.Values.Length;i++)
            {
                if((mask&(1UL<<i))==0)continue;
                float v=(float)r.ReadHalf();
                if(!float.IsFinite(v))throw new InvalidDataException("Animator value");
                input.Values[i]=v;
            }
            try
            {
                for(int i=0;i<input.Integers.Length;i++)
                    if((mask&(1UL<<(i+input.Values.Length)))!=0)input.Integers[i]=r.Read7BitEncodedInt();
            }
            catch(FormatException e){throw new InvalidDataException("Animator integer",e);}
            int limit=hands ? AnimatorNames.HandLayers.Length : AnimatorNames.Layers.Length;
            int n=Count(r.ReadByte(),limit);
            if(n==0)return;
            input.Layers=new LayerSample[n];
            int prev=-1;
            for(int i=0;i<n;++i)
            {
                int header=r.ReadByte();
                byte id=(byte)(header&63);
                if(id<=prev || id>=limit || header>=192)throw new InvalidDataException("Animator layer");
                prev=id;
                float weight=r.ReadByte()/255f;
                if((header&64)!=0)
                {
                    input.Layers[i]=new LayerSample(id,0,0,weight);
                    continue;
                }
                int state=r.ReadInt32();
                float phase=Number(r);
                if(state==0 || MathF.Abs(phase)>=100000)throw new InvalidDataException("Animator state");
                int next=0;
                float nextPhase=0, mix=0;
                if((header&128)!=0)
                {
                    next=r.ReadInt32();
                    nextPhase=Number(r);
                    mix=r.ReadByte()/255f;
                    if(next==0 || MathF.Abs(nextPhase)>=100000)throw new InvalidDataException("Animator transition");
                }
                input.Layers[i]=new LayerSample(id,state,phase,weight,next,nextPhase,mix);
            }
        }
    }
}
