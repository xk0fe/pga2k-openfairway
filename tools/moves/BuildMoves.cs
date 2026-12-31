// Builds the animation bundles the mods play on the golfer: walking and running for The Climb and Immersive
// Mode, sitting at the wheel of a golf cart for Immersive Mode. Run by tools/make-moves.ps1 inside a throwaway
// Unity project: it imports the Universal Animation Library by Quaternius (CC0) as a human character, keeps
// the few clips the mods play and writes them to asset bundles, each with a small list beside it.
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class BuildMoves
{
    private const string Moves = "openfairway-moves", Seat = "openfairway-seat";

    // Clip in the library, its name in the bundle, whether it loops, whether it travels, the bundle it goes in.
    private static readonly (string Source, string Name, bool Loop, bool Travels, string Bundle)[] Wanted =
    {
        ("Idle_Loop", "Idle", true, false, Moves),
        ("Walk_Formal_Loop", "Walk", true, true, Moves),
        ("Jog_Fwd_Loop", "Run", true, true, Moves),
        ("Driving_Loop", "Drive", true, false, Seat),
        ("Sitting_Idle_Loop", "Sit", true, false, Seat),
        ("Sitting_Enter", "SitDown", false, false, Seat),
        ("Sitting_Exit", "StandUp", false, false, Seat),
    };

    private const string Model = "Assets/UAL1_Standard_RM.fbx";

    public static void Run()
    {
        var output = Path.GetFullPath("Bundle");
        Directory.CreateDirectory(output);

        var importer = (ModelImporter)AssetImporter.GetAtPath(Model);
        importer.bakeAxisConversion = true;
        importer.animationType = ModelImporterAnimationType.Human;
        importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
        importer.importAnimation = true;
        importer.SaveAndReimport();

        // The bone that carries the travel over the ground.
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Model);
        var root = prefab.GetComponentsInChildren<Transform>(true).First(t => t.name == "root");
        importer.motionNodeName = AnimationUtility.CalculateTransformPath(root, prefab.transform);

        var takes = importer.defaultClipAnimations;
        var kept = new List<ModelImporterClipAnimation>();
        foreach (var (source, name, loop, travels, _) in Wanted)
        {
            var take = takes.FirstOrDefault(t => t.name == source || t.name.EndsWith("|" + source));
            if (take == null) throw new System.Exception("The library has no clip " + source);
            take.name = name;
            take.loopTime = loop;
            take.loopPose = false;
            // The pose keeps the turn and height the animator drew. Travel stays out of the pose, so a clip
            // plays on the spot and the mod moves the character itself.
            take.lockRootRotation = true;
            take.keepOriginalOrientation = true;
            take.lockRootHeightY = true;
            take.keepOriginalPositionY = true;
            take.lockRootPositionXZ = !travels;
            take.keepOriginalPositionXZ = true;
            kept.Add(take);
        }
        importer.clipAnimations = kept.ToArray();
        importer.SaveAndReimport();

        var avatar = AssetDatabase.LoadAllAssetsAtPath(Model).OfType<Avatar>().First();
        if (!avatar.isValid || !avatar.isHuman) throw new System.Exception("The library did not import as a human");

        // How long the legs of the library's character are, to scale speeds to other bodies.
        var figure = Object.Instantiate(prefab);
        var animator = figure.GetComponent<Animator>();
        float Gap(HumanBodyBones a, HumanBodyBones b) => Vector3.Distance(animator.GetBoneTransform(a).position, animator.GetBoneTransform(b).position);
        var leg = Gap(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg) + Gap(HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot);
        var scale = animator.humanScale;
        Object.DestroyImmediate(figure);

        AssetDatabase.DeleteAsset("Assets/Moves");
        AssetDatabase.CreateFolder("Assets", "Moves");
        var paths = Wanted.Select(w => w.Bundle).Distinct().ToDictionary(b => b, b => new List<string>());
        var lists = paths.Keys.ToDictionary(b => b, b => new StringBuilder());
        var inv = CultureInfo.InvariantCulture;
        foreach (var list in lists.Values)
        {
            list.AppendLine("# name length speed loop   (seconds, metres a second on legs of " + leg.ToString("0.####", inv) + " m, human scale " + scale.ToString("0.####", inv) + ")");
            list.AppendLine("legs " + leg.ToString("0.####", inv));
        }
        foreach (var clip in AssetDatabase.LoadAllAssetsAtPath(Model).OfType<AnimationClip>().Where(c => !c.name.StartsWith("__preview__")))
        {
            var want = Wanted.First(w => w.Name == clip.name);
            var copy = new AnimationClip();
            EditorUtility.CopySerialized(clip, copy);
            copy.name = clip.name;
            var path = "Assets/Moves/" + clip.name + ".anim";
            AssetDatabase.CreateAsset(copy, path);
            paths[want.Bundle].Add(path);
            lists[want.Bundle].AppendLine(string.Join(" ", clip.name, clip.length.ToString("0.####", inv), clip.averageSpeed.z.ToString("0.####", inv), want.Loop ? "1" : "0"));
            Debug.Log("move " + clip.name + " length " + clip.length + " speed " + clip.averageSpeed + " human " + clip.humanMotion + " loop " + clip.isLooping);
        }
        if (paths.Values.Sum(p => p.Count) != Wanted.Length) throw new System.Exception("Expected " + Wanted.Length + " clips, found " + paths.Values.Sum(p => p.Count));
        Stand(AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/Moves/Idle.anim"), AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/Moves/Walk.anim"));
        AssetDatabase.SaveAssets();

        var builds = paths.Select(p => new AssetBundleBuild { assetBundleName = p.Key, assetNames = p.Value.ToArray() }).ToArray();
        var manifest = BuildPipeline.BuildAssetBundles(output, builds,
            BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.ForceRebuildAssetBundle, BuildTarget.StandaloneWindows64);
        if (manifest == null) throw new System.Exception("The bundles were not built");
        foreach (var list in lists) File.WriteAllText(Path.Combine(output, list.Key + ".txt"), list.Value.ToString());
        Debug.Log("moves built: " + string.Join(", ", paths.Values.SelectMany(p => p)));
    }

    // ---- standing --------------------------------------------------------------------------------------------

    /// <summary>Numbers to try a stand with instead of the ones written here: by their name below, or by the
    /// name of a muscle for something added to it.</summary>
    internal static readonly Dictionary<string, float> Try = new Dictionary<string, float>();
    private static float Pose(string name, float usual) => Try.TryGetValue(name, out var value) ? value : usual;

    private static EditorCurveBinding Named(string name) => EditorCurveBinding.FloatCurve("", typeof(Animator), name);
    private static AnimationCurve Curve(AnimationClip clip, string name) =>
        AnimationUtility.GetEditorCurve(clip, Named(name)) ?? throw new System.Exception(clip.name + " has no curve " + name);
    private static float Mean(AnimationClip clip, string name, int samples = 60) =>
        Enumerable.Range(0, samples).Average(i => Curve(clip, name).Evaluate(clip.length * i / samples));
    private static Vector3 Place(AnimationClip clip, string name, float t) =>
        new Vector3(Curve(clip, name + ".x").Evaluate(t), Curve(clip, name + ".y").Evaluate(t), Curve(clip, name + ".z").Evaluate(t));
    private static Quaternion Turn(AnimationClip clip, string name, float t) => Quaternion.Normalize(new Quaternion(
        Curve(clip, name + ".x").Evaluate(t), Curve(clip, name + ".y").Evaluate(t), Curve(clip, name + ".z").Evaluate(t), Curve(clip, name + ".w").Evaluate(t)));

    /// <summary>Makes the library's idle a plain stand. As it comes it is a ready stance: feet wide and one
    /// ahead of the other, the body turned a little and the head turned back. Here the feet go side by side
    /// under the hips, the body faces ahead, and the back and arms take the carriage of the walk, so that
    /// stopping and setting off change little. The breathing of the idle stays on top.</summary>
    internal static void Stand(AnimationClip idle, AnimationClip walk)
    {
        const float rate = 30;
        float apart = Pose("apart", .105f), behind = Pose("behind", -.03f), height = Pose("height", .972f), toeOut = Pose("toeOut", 7), upright = Pose("upright", 1);
        var count = Mathf.RoundToInt(idle.length * rate) + 1;
        var made = new Dictionary<string, Keyframe[]>();
        void Key(string name, int i, float value)
        {
            if (!made.TryGetValue(name, out var keys)) made[name] = keys = new Keyframe[count];
            keys[i] = new Keyframe(i / rate, value);
        }

        // The body: where it was, without the turn, over the middle of the feet, and as high as legs that are
        // nearly straight carry it.
        Vector3 middle = new Vector3(Mean(idle, "RootT.x"), Mean(idle, "RootT.y"), Mean(idle, "RootT.z"));
        var ahead = Turn(idle, "RootQ", 0) * Vector3.forward;
        var unturn = Quaternion.AngleAxis(-Mathf.Atan2(ahead.x, ahead.z) * Mathf.Rad2Deg, Vector3.up);
        // The ready stance leans back from the hips. Somebody standing about is upright.
        var straighten = Quaternion.AngleAxis(upright, Vector3.right);

        // A foot flat on the ground and pointing ahead: the one the walk stands on as the other passes it.
        var feet = new[] { ("LeftFoot", .26f, -1), ("RightFoot", .76f, 1) };
        var floor = float.MaxValue;
        for (var i = 0; i < count; i++)
            floor = Mathf.Min(floor, (Place(idle, "RootT", i / rate) + Turn(idle, "RootQ", i / rate) * Place(idle, "LeftFootT", i / rate)).y);
        var flat = new Quaternion[2];
        for (var side = 0; side < 2; side++)
        {
            var t = feet[side].Item2 * walk.length;
            var seen = Turn(walk, "RootQ", t) * Turn(walk, feet[side].Item1 + "Q", t);
            var heading = Turn(walk, "RootQ", t) * Vector3.forward;
            flat[side] = Quaternion.AngleAxis(feet[side].Item3 * toeOut - Mathf.Atan2(heading.x, heading.z) * Mathf.Rad2Deg, Vector3.up) * seen;
            Debug.Log("stand: " + feet[side].Item1 + " floor " + floor + " walk foot at " + (Place(walk, "RootT", t) + Turn(walk, "RootQ", t) * Place(walk, feet[side].Item1 + "T", t)));
        }

        for (var i = 0; i < count; i++)
        {
            var t = i / rate;
            var at = Place(idle, "RootT", t) - middle + new Vector3(0, height, 0);
            var turn = unturn * Turn(idle, "RootQ", t) * straighten;
            Key("RootT.x", i, at.x); Key("RootT.y", i, at.y); Key("RootT.z", i, at.z);
            Key("RootQ.x", i, turn.x); Key("RootQ.y", i, turn.y); Key("RootQ.z", i, turn.z); Key("RootQ.w", i, turn.w);
            // The feet are kept in the frame of the body, and stand still on the ground while it sways.
            for (var side = 0; side < 2; side++)
            {
                var name = feet[side].Item1;
                var foot = Quaternion.Inverse(turn) * (new Vector3(feet[side].Item3 * apart, floor, behind - feet[side].Item3 * .012f) - at);
                var facing = Quaternion.Inverse(turn) * flat[side];
                Key(name + "T.x", i, foot.x); Key(name + "T.y", i, foot.y); Key(name + "T.z", i, foot.z);
                Key(name + "Q.x", i, facing.x); Key(name + "Q.y", i, facing.y); Key(name + "Q.z", i, facing.z); Key(name + "Q.w", i, facing.w);
            }
        }

        // Legs that hang straight down. The feet above say where they end; this says which way the knees point.
        var legs = new (string, float)[]
        {
            ("Upper Leg Front-Back", .55f), ("Upper Leg In-Out", -.02f), ("Upper Leg Twist In-Out", .02f), ("Lower Leg Stretch", .9f),
            ("Lower Leg Twist In-Out", 0), ("Foot Up-Down", -.05f), ("Foot Twist In-Out", 0), ("Toes Up-Down", 0),
        };
        foreach (var side in new[] { "Left ", "Right " })
            foreach (var (name, value) in legs)
                for (var i = 0; i < count; i++) Key(side + name, i, value);

        // Back, neck and head: held as in the walk, moving as in the idle. The head looks ahead.
        foreach (var name in new[] { "Chest Front-Back", "Chest Left-Right", "Chest Twist Left-Right", "UpperChest Front-Back", "UpperChest Left-Right",
                     "UpperChest Twist Left-Right", "Neck Nod Down-Up", "Neck Tilt Left-Right", "Neck Turn Left-Right", "Head Nod Down-Up",
                     "Head Tilt Left-Right", "Head Turn Left-Right" })
        {
            var was = Mean(idle, name);
            var centre = name.Contains("Front-Back") || name.Contains("Nod") ? Mathf.Lerp(was, Mean(walk, name), Pose("likeWalk", 1)) : 0;
            // The walk looks at the ground a few steps ahead. Standing, the head is up.
            centre += Pose(name, name == "Head Nod Down-Up" ? .1f : name == "Neck Nod Down-Up" ? .08f : 0);
            for (var i = 0; i < count; i++) Key(name, i, centre + Curve(idle, name).Evaluate(i / rate) - was);
        }
        // Shoulders and arms: the same on both sides, at the middle of their swing in the walk.
        foreach (var name in new[] { "Shoulder Down-Up", "Shoulder Front-Back", "Arm Down-Up", "Arm Front-Back", "Arm Twist In-Out", "Forearm Stretch",
                     "Forearm Twist In-Out", "Hand Down-Up", "Hand In-Out" })
        {
            var centre = (Mean(walk, "Left " + name) + Mean(walk, "Right " + name)) / 2;
            // The arms hang straight down beside the legs: the walk carries them a little behind, and bent.
            centre += Pose(name, name == "Arm Front-Back" ? -.15f : name == "Forearm Stretch" ? .2f : 0);
            var less = name.StartsWith("Shoulder") ? .6f : 1;
            foreach (var side in new[] { "Left ", "Right " })
            {
                var was = Mean(idle, side + name);
                for (var i = 0; i < count; i++) Key(side + name, i, centre + (Curve(idle, side + name).Evaluate(i / rate) - was) * less);
            }
        }

        foreach (var (name, keys) in made)
        {
            // A loop: it ends as it begins.
            keys[count - 1].value = keys[0].value;
            var curve = new AnimationCurve(keys);
            for (var i = 0; i < count; i++) curve.SmoothTangents(i, 0);
            AnimationUtility.SetEditorCurve(idle, Named(name), curve);
        }
        EditorUtility.SetDirty(idle);
    }
}
