using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT.InventoryLogic;
using EFT.UI;
using HarmonyLib;

namespace RaidReplay
{
    // EFT builds the menu and the windows. Only intercept actions belonging
    // to our detached instances; no changes to the game's static action lists.
    internal sealed class ArchiveItemContext : IDisposable
    {
        static readonly Dictionary<IntPtr,ArchiveItemContext> contexts = new();
        static readonly Dictionary<IntPtr,ArchiveItemContext> actions = new();
        internal readonly OtherPlayerProfileItemContext Native;
        internal readonly CharacterPanel Panel;
        internal Item Item => Native.Item;
        internal readonly bool CanOpen;
        internal static bool Ready { get; private set; }
        OtherPlayerProfileItemContextInteraction interaction;
        readonly Il2CppSystem.Collections.Generic.List<EItemInfoButton> options = new();

        public ArchiveItemContext(CharacterPanel panel, Item item)
        {
            Panel=panel;
            Native=new OtherPlayerProfileItemContext(item,EItemViewType.OtherPlayerProfile);
            CanOpen=item.TryCast<CompoundItem>()?.Grids?.Length>0;
            options.Add(EItemInfoButton.Inspect);
            if(CanOpen) options.Add(EItemInfoButton.Open);
            contexts.Add(Native.Pointer,this);
        }
        public ContextInteractions<EItemInfoButton> Actions()
        {
            if(interaction==null)
            {
                interaction=new OtherPlayerProfileItemContextInteraction(Native,ItemUiContext.Instance,null);
                actions.Add(interaction.Pointer,this);
            }
            return interaction;
        }
        internal static bool Lookup(ItemContext item, out ArchiveItemContext ctx)
        {
            ctx=null;
            return contexts.Count!=0 && item!=null && contexts.TryGetValue(item.Pointer,out ctx);
        }
        public static void Install(Harmony hooks)
        {
            void Hook(Type type,string method,string prefix)
            {
                var target=AccessTools.DeclaredMethod(type,method);
                if(target==null || target.IsDefined(typeof(Il2CppInterop.Common.Attributes.SharedBodyAttribute),false))
                    throw new InvalidOperationException(type.Name+"."+method);
                hooks.Patch(target,prefix:new HarmonyMethod(typeof(ArchiveItemContext),prefix));
            }
            var owner=typeof(BaseItemContextInteractions);
            Hook(owner,"ExecuteInteractionInternal",nameof(Execute));
            Hook(owner,"IsActive",nameof(Active));
            Hook(owner,"IsInteractive",nameof(Interactive));
            Hook(typeof(OtherPlayerProfileItemContextInteraction),"get_AvailableInteractions",nameof(Available));
            Ready=true;
        }
        static bool Find(BaseItemContextInteractions instance,out ArchiveItemContext ctx)
        {
            ctx=null;
            return actions.Count!=0 && instance!=null && actions.TryGetValue(instance.Pointer,out ctx);
        }
        static bool Available(OtherPlayerProfileItemContextInteraction __instance,
            ref Il2CppSystem.Collections.Generic.IEnumerable<EItemInfoButton> __result)
        {
            if(!Find(__instance,out var ctx)) return true;
            __result=ctx.options;
            return false;
        }
        static bool Active(BaseItemContextInteractions __instance,EItemInfoButton __0,ref bool __result)
        {
            if(!Find(__instance,out var ctx)) return true;
            __result=ctx.options.Contains(__0);
            return false;
        }
        static bool Interactive(BaseItemContextInteractions __instance,EItemInfoButton __0,ref IResult __result)
        {
            if(!Find(__instance,out var ctx)) return true;
            __result=ctx.options.Contains(__0) ? SuccessfulResult.New : new FailedResult(string.Empty);
            return false;
        }
        static bool Execute(BaseItemContextInteractions __instance,EItemInfoButton __0)
        {
            if(!Find(__instance,out var ctx)) return true;
            if(ctx.options.Contains(__0)) ctx.Panel.SelectAction(ctx.Item,__0);
            return false;
        }
        public void Dispose()
        {
            if(interaction!=null) actions.Remove(interaction.Pointer);
            contexts.Remove(Native.Pointer);
            Native.Dispose();
        }
    }
}
