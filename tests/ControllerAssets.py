"""Optional offline checks for the installed SPT 5.0.1 assets (UnityPy 1.25.4).
Read only. Do not copy game assets into the project or the release.
"""
import argparse
import collections
import gc
import json
from pathlib import Path
import re
import UnityPy

parser = argparse.ArgumentParser()
parser.add_argument("game", type=Path)
args = parser.parse_args()
base = args.game / "EscapeFromTarkov_Data/StreamingAssets/Windows"
manifest = json.loads((base / "Windows.json").read_text(encoding="utf-8-sig"))
actors = base / "assets/content/characters/controllers"
source = Path(__file__).resolve().parents[1] / "src"
model = (source / "Motion.cs").read_text(encoding="utf-8-sig")
callbacks = (source / "GameLocomotion.cs").read_text(encoding="utf-8-sig")


def channel_list(field):
    block = re.search(r"\b" + field + r"\s*=\s*\{(.*?)\};", model, re.S).group(1)
    names = re.findall(r'"([^"]+)"', block)
    assert len(set(names)) == len(names), field
    return set(names)


def enumeration(field):
    block = re.search(r"enum " + field + r"[^{]*\{(.*?)\}", model, re.S).group(1)
    return {entry.strip().split("=")[0].strip() for entry in block.split(",")} - {"Count"}


body_names = {1: enumeration("Axis"), 3: channel_list("Integers"), 4: enumeration("Switch")}
hand_names = {1: channel_list("HandFloats"), 3: channel_list("HandIntegers"), 4: channel_list("HandBools"), 9: channel_list("HandTriggers")}
entries = set(re.findall(r'"(Base Layer\.[^"]+)"', model))
assert len(entries) >= 6


def skeleton(name):
    env = UnityPy.load(str(base / ("assets/content/commonprefabs/" + name + ".bundle")))
    for obj in env.objects:
        if obj.type.name != "Animator":
            continue
        anim = obj.read()
        root = next(s.component.read() for s in anim.m_GameObject.read().m_Component
                    if s.component.type.name == "Transform")
        joint = next((p.read() for p in root.m_Children
                      if p.read().m_GameObject.read().m_Name == "Root_Joint"), None)
        if joint is None:
            continue
        assert bool(anim.m_ApplyRootMotion) == (name == "player"), name
        p, q = joint.m_LocalPosition, joint.m_LocalRotation
        if name in ("menuplayer", "player"):
            assert max(map(abs, (p.x, p.y, p.z, q.x, q.y, q.z, abs(q.w)-1))) < 1e-6, name

        def walk(node, path):
            path += node.m_GameObject.read().m_Name
            yield path
            for child in node.m_Children:
                yield from walk(child.read(), path + "/")

        return {p for p in walk(joint, "") if p.split("/")[-1].startswith("Base Human")}
    raise AssertionError(name)


menu = skeleton("menuplayer")
assert len(menu) == 66 and menu == skeleton("player") == skeleton("playersimple")
print("PASS • 66 identical relative bone paths on three EFT skeletons")

behaviours = collections.Counter()


def layout(t):
    controller = t.m_Controller
    names = dict(t.m_TOS)
    layers = [names[l.data.m_Binding] for l in controller.m_LayerArray]
    params = collections.defaultdict(set)
    for v in controller.m_Values.data.m_ValueArray:
        params[v.m_Type].add(names[v.m_ID])
    for b in t.m_StateMachineBehaviours:
        name = b.read().m_Script.read().m_ClassName
        assert name in callbacks, (t.m_Name, name)
        behaviours[name] += 1
    return layers, params, names


rigs = ["PlayerAnimController", "BaseBotAnimController", "BoarBotAnimController",
        "TagillaBotAnimController", "Player_anim_controller"]
for name in rigs:
    assert '"' + name + '"' in model, name
    folder = actors if name == rigs[-1] else actors / "animationcontrollers"
    file = folder / (name.lower() + ".bundle")
    assert file.relative_to(base).as_posix() in manifest
    env = UnityPy.load(str(file))
    paths = [k for k in env.container if k.lower() == file.relative_to(base).with_suffix(".controller").as_posix()]
    assert len(paths) == 1, (name, paths)
    asset = env.container[paths[0]].read()
    assert asset.m_Name == name
    layers, params, names = layout(asset)
    assert layers[0] == "Base Layer"
    assert not set(layers) - channel_list("Layers") - {"GUI", "New Layer"}, name
    for kind, expected in body_names.items():
        assert expected <= params[kind], (name, kind, expected - params[kind])
    machine = asset.m_Controller.m_StateMachineArray[0].data
    states = {names[s.data.m_FullPathID] for s in machine.m_StateConstantArray}
    assert entries <= states, (name, entries - states)
    print("PASS •", name, len(layers), "layers,", len(states), "base states")

seen = collections.defaultdict(set)
checked_grenade = False
hand_layers = set()
total = 0
files = sorted((base / "assets/content/weapons").rglob("*_container.bundle"))
for i, file in enumerate(files):
    env = UnityPy.load(str(file))
    for obj in env.objects:
        if obj.type.name != "AnimatorController":
            continue
        controller = obj.read()
        layers, params, names = layout(controller)
        if "Hands" not in layers:
            continue
        if file.name == "weapon_grenade_rgd5_container.bundle":
            machine = controller.m_Controller.m_StateMachineArray[0].data
            states = [s.data for s in machine.m_StateConstantArray]
            edges = {}
            for state in states:
                for transition in state.m_TransitionConstantArray:
                    d = transition.data
                    dest = states[d.m_DestinationState]
                    edges[names[state.m_NameID], names[dest.m_NameID]] = {
                        (names[c.data.m_EventID], c.data.m_ConditionMode, c.data.m_EventThreshold)
                        for c in d.m_ConditionConstantArray}
            assert ("Active", 1, 0) in edges["SPAWN", "OUT TO IDLE"]
            assert ("OUT TO IDLE", "IDLE") in edges
            for prefix, field in [("", "GrenadeFire"), ("ALT ", "GrenadeAltFire")]:
                fire = prefix + "FIRE"
                assert (field, 3, 0) in edges["IDLE", fire + " START"]
                assert (fire + " START", fire + " IDLE") in edges
                assert (field, 3, 1) in edges[fire + " IDLE", fire]
            checked_grenade = True
            print("PASS • EFT RGD-5 draw, hold and both throw transitions")
        assert layers[0] == "Hands", (controller.m_Name, layers)
        total += 1
        hand_layers.update(layers)
        for kind in hand_names:
            seen[kind].update(params[kind])
    if i % 10 == 0:
        gc.collect()
assert total >= 200
assert checked_grenade
assert hand_layers == channel_list("HandLayers"), hand_layers ^ channel_list("HandLayers")
for kind, expected in hand_names.items():
    assert expected == seen[kind], (kind, expected ^ seen[kind])
print("PASS •", total, "hands controllers,", len(hand_layers), "layer names,",
      sum(len(p) for p in seen.values()), "typed item parameters")
print("PASS •", len(behaviours), "state behaviour types covered by the replay gate")
