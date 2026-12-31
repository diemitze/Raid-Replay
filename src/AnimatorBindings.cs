using System;
using System.Collections.Generic;
using UnityEngine;

namespace RaidReplay
{
    // Match by parameter hash and type, never by offset. The fast bot
    // controllers do not have the same indices as the player controller.
    internal sealed class AnimatorBindings
    {
        internal readonly record struct Binding(int Index,int Hash);
        static readonly string[] bodyFloats=Enum.GetNames<Axis>()[..^1];
        static readonly string[] bodyFlags=Enum.GetNames<Switch>();
        internal readonly Binding[] Floats, Integers, Bools, Triggers;
        internal readonly int[] Layers;

        internal AnimatorBindings(bool hands, int count, Func<int,int> hashAt,
            Func<int,AnimatorControllerParameterType> typeAt,int layers,Func<int,string> nameAt)
        {
            if(count is <0 or >1024 || layers is <0 or >96)
                throw new InvalidOperationException("EFT Animator layout");
            var parameters=new Dictionary<int,AnimatorControllerParameterType>(count);
            for(int i=0;i<count;i++)parameters[hashAt(i)]=typeAt(i);
            Binding[] Bind(string[] names,AnimatorControllerParameterType wanted)
            {
                var bound=new List<Binding>();
                for(int i=0;i<names.Length;i++)
                {
                    // The equipped prefab supplies its own grip and stock geometry.
                    if(hands && names[i] is "Grip" or "GripWeight" or "ShoulderReach" or "Hvat")continue;
                    int hash=Animator.StringToHash(names[i]);
                    if(parameters.TryGetValue(hash,out var type) && type==wanted)bound.Add(new(i,hash));
                }
                return bound.ToArray();
            }
            Floats=Bind(hands?AnimatorNames.HandFloats:bodyFloats,AnimatorControllerParameterType.Float);
            Bools=Bind(hands?AnimatorNames.HandBools:bodyFlags,AnimatorControllerParameterType.Bool);
            Integers=Bind(hands?AnimatorNames.HandIntegers:AnimatorNames.Integers,AnimatorControllerParameterType.Int);
            Triggers=hands ? Bind(AnimatorNames.HandTriggers,AnimatorControllerParameterType.Trigger) : Array.Empty<Binding>();
            var expected=hands ? AnimatorNames.HandLayers : AnimatorNames.Layers;
            Layers=new int[expected.Length];
            Array.Fill(Layers,-1);
            for(int i=0;i<layers;i++)
            {
                string name=nameAt(i);
                int id=Array.IndexOf(expected,name);
                if(id>=0) Layers[id]=i;
            }
        }
        internal static AnimatorBindings Read(IAnimator source,bool hands)=>
            new(hands,source.parameterCount,source.GetParameterNameHash,source.GetParameterType,
                source.layerCount,source.GetLayerName);
        internal static AnimatorBindings Read(Animator source,bool hands)
        {
            var parameters=source.parameters;
            return new(hands,parameters.Length,i=>parameters[i].nameHash,i=>parameters[i].type,
                source.layerCount,source.GetLayerName);
        }
    }

    // Only read IAnimator on the Unity thread. The tape writer receives
    // scalar inputs and layer clocks, never an animator or controller.
    internal sealed class AnimatorReader
    {
        readonly bool hands;
        IAnimator source;
        AnimatorBindings bindings;
        bool failed, noLayers, noTransitions, noRate;
        int available;
        internal AnimatorReader(bool hands)=>this.hands=hands;

        internal void Reset()
        {
            source=null;
            bindings=null;
            failed=noLayers=noTransitions=noRate=false;
        }

        internal bool Read(IAnimator current,AnimatorInput input,bool weightsOnly=false)
        {
            if(current==null)return false;
            if(!GameThread.Same(source,current))
            {
                Reset();
                source=current;
            }
            if(failed)return false;
            try
            {
                if(bindings==null)
                {
                    if(current.layerCount<=0)return false;
                    bindings=AnimatorBindings.Read(current,hands);
                    available=0;
                    foreach(int i in bindings.Layers) if(i>=0)available++;
                    if(available==0 || bindings.Layers[0]<0 || (!hands && bindings.Floats.Length<5))
                        throw new InvalidOperationException("Unrecognised EFT Animator");
                }
                foreach(var field in bindings.Floats)
                {
                    float v=current.GetFloat(field.Hash);
                    if(float.IsFinite(v))input.Values[field.Index]=v;
                }
                foreach(var field in bindings.Bools)
                {
                    ulong bit=1UL<<field.Index;
                    if(current.GetBool(field.Hash))input.Flags|=bit;
                    else input.Flags&=~bit;
                }
                foreach(var field in bindings.Integers)input.Integers[field.Index]=current.GetInteger(field.Hash);
            }
            catch(Exception e)
            {
                failed=true;
                Plugin.Log.LogWarning(hands?"Параметры предмета EFT":"Параметры движения EFT",e);
                return false;
            }
            if(!noLayers)
            {
                try { ReadLayers(input,weightsOnly); }
                catch(Exception e)
                {
                    noLayers=true;
                    Plugin.Log.LogWarning("Анимация EFT записывается без времени слоёв",e);
                }
            }
            return true;
        }

        static bool Usable(float value)=>MathF.Abs(value)<100000;
        void ReadLayers(AnimatorInput input,bool weightsOnly)
        {
            if(!noRate)
            {
                try
                {
                    float rate=source.speed;
                    if(rate is >0 and <=8)input.Rate=rate;
                }
                catch(Exception){noRate=true;}
            }
            var layers=new LayerSample[available];
            int used=0;
            for(byte id=0;id<bindings.Layers.Length;id++)
            {
                int i=bindings.Layers[id];
                if(i<0)continue;
                // The base layer always contributes even when GetLayerWeight(0) reports zero.
                float weight=i==0 ? 1 : source.GetLayerWeight(i);
                if(!float.IsFinite(weight))continue;
                weight=Math.Clamp(weight,0,1);
                int state=0,next=0;
                float phase=0,offset=0,mix=0;
                if(!weightsOnly && weight>0 && (hands || id is 0 or 1 or 2 or 10 or 12 or 13 or 14 or 15 or >=17))
                {
                    var s=source.GetCurrentAnimatorStateInfo(i);
                    if(Usable(s.normalizedTime))
                    {
                        state=s.fullPathHash!=0?s.fullPathHash:s.shortNameHash;
                        phase=s.normalizedTime;
                    }
                    if(state!=0 && !noTransitions && source.IsInTransition(i))
                    {
                        try
                        {
                            var after=source.GetNextAnimatorStateInfo(i);
                            float t=source.GetTransitionNormalizedTime(i);
                            if(Usable(after.normalizedTime) && float.IsFinite(t))
                            {
                                next=after.fullPathHash!=0?after.fullPathHash:after.shortNameHash;
                                offset=after.normalizedTime;
                                mix=Math.Clamp(t,0,1);
                            }
                        }
                        catch(Exception){noTransitions=true;}
                    }
                }
                layers[used++]=new LayerSample(id,state,phase,weight,next,offset,mix);
            }
            if(used!=layers.Length)Array.Resize(ref layers,used);
            input.Layers=layers;
        }
    }
}
