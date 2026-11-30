using System;
using Eremite.Controller;
using Eremite.MapObjects;
using Eremite.Services;
using HarmonyLib;
using UnityEngine;
using Random = System.Random;

namespace ATS_Multiplayer;

/// <summary>
/// L-02, the same picture on every game. A settlement's map objects take their look as they are made: a deposit's, lake's
/// or spring's variant from the map's generator (<see cref="MapGenerationService.MapRandom"/>, seeded only while a new
/// settlement is generated, and from an unseeded one on a load), and every tree's, ore's, deposit's, lake's and spring's
/// scale, offset and turn from Unity's generator (seeded only while generating too). A tree's variant is in the state.
/// So two games, or one game loading twice, show a different forest. In a session both generators are seeded for each
/// object from the settlement's seed, the kind of object and its field, around the object's own set-up, and given back
/// as they were: every game draws the same look for the same object, and nothing else drawn from them changes.
/// </summary>
internal static class SameLooks
{
    public static int Seeded { get; private set; }

    /// <summary>In a session (hosting or joined): every settlement made or loaded then takes the same looks on every game.</summary>
    private static bool Active => Session.Instance != null && Session.Instance.InRoom;

    private static int SettlementSeed => GameController.Instance?.GameServices?.StateService?.State?.conditions?.seed ?? 0;

    private static int ObjectSeed(int kind, Vector2Int field)
    {
        unchecked
        {
            int hash = SettlementSeed;
            hash = hash * 486187739 + kind;
            hash = hash * 486187739 + field.x;
            hash = hash * 486187739 + field.y;
            return hash;
        }
    }

    /// <summary>What a set-up found, given back after it.</summary>
    internal struct Saved
    {
        public bool Seeded;
        public UnityEngine.Random.State Unity;
        public Random Map;
    }

    public static Saved Begin(int kind, Vector2Int field)
    {
        if (!Active)
        {
            return default;
        }

        int seed = ObjectSeed(kind, field);
        Saved saved = new Saved { Seeded = true, Unity = UnityEngine.Random.state };
        UnityEngine.Random.InitState(seed);
        if (GameController.Instance?.GameServices?.MapGenerationService is MapGenerationService map)
        {
            saved.Map = map.MapRandom;
            map.MapRandom = new Random(seed);
        }

        Seeded++;
        return saved;
    }

    public static void End(Saved saved)
    {
        if (!saved.Seeded)
        {
            return;
        }

        UnityEngine.Random.state = saved.Unity;
        if (GameController.Instance?.GameServices?.MapGenerationService is MapGenerationService map)
        {
            map.MapRandom = saved.Map;
        }
    }
}

/// <summary>L-02: each map object's set-up, and the loader's pick of a deposit's, lake's or spring's variant, seeded per object.</summary>
[HarmonyPatch]
internal static class SameLooks_Patches
{
    [HarmonyPatch(typeof(NaturalResource), nameof(NaturalResource.SetUp)), HarmonyPrefix]
    private static void TreeBefore(NaturalResourceState state, out SameLooks.Saved __state) => __state = SameLooks.Begin(1, state.position);

    [HarmonyPatch(typeof(NaturalResource), nameof(NaturalResource.SetUp)), HarmonyFinalizer]
    private static void TreeAfter(SameLooks.Saved __state) => SameLooks.End(__state);

    [HarmonyPatch(typeof(Ore), nameof(Ore.SetUp)), HarmonyPrefix]
    private static void OreBefore(OreState state, out SameLooks.Saved __state) => __state = SameLooks.Begin(2, state.position);

    [HarmonyPatch(typeof(Ore), nameof(Ore.SetUp)), HarmonyFinalizer]
    private static void OreAfter(SameLooks.Saved __state) => SameLooks.End(__state);

    [HarmonyPatch(typeof(ResourceDeposit), nameof(ResourceDeposit.SetUp)), HarmonyPrefix]
    private static void DepositBefore(ResourceDepositState state, out SameLooks.Saved __state) => __state = SameLooks.Begin(3, state.position);

    [HarmonyPatch(typeof(ResourceDeposit), nameof(ResourceDeposit.SetUp)), HarmonyFinalizer]
    private static void DepositAfter(SameLooks.Saved __state) => SameLooks.End(__state);

    [HarmonyPatch(typeof(Lake), nameof(Lake.SetUp)), HarmonyPrefix]
    private static void LakeBefore(LakeState state, out SameLooks.Saved __state) => __state = SameLooks.Begin(4, state.position);

    [HarmonyPatch(typeof(Lake), nameof(Lake.SetUp)), HarmonyFinalizer]
    private static void LakeAfter(SameLooks.Saved __state) => SameLooks.End(__state);

    [HarmonyPatch(typeof(Spring), nameof(Spring.SetUp)), HarmonyPrefix]
    private static void SpringBefore(SpringState state, out SameLooks.Saved __state) => __state = SameLooks.Begin(5, state.position);

    [HarmonyPatch(typeof(Spring), nameof(Spring.SetUp)), HarmonyFinalizer]
    private static void SpringAfter(SameLooks.Saved __state) => SameLooks.End(__state);

    // The loader picks a deposit's, lake's or spring's variant before the object's set-up: seeded the same way
    [HarmonyPatch(typeof(Eremite.Controller.Generator.GameLoader), nameof(Eremite.Controller.Generator.GameLoader.CreateResourcesDeposit)), HarmonyPrefix]
    private static void LoaderDepositBefore(ResourceDepositState state, out SameLooks.Saved __state) => __state = SameLooks.Begin(3, state.position);

    [HarmonyPatch(typeof(Eremite.Controller.Generator.GameLoader), nameof(Eremite.Controller.Generator.GameLoader.CreateResourcesDeposit)), HarmonyFinalizer]
    private static void LoaderDepositAfter(SameLooks.Saved __state) => SameLooks.End(__state);

    [HarmonyPatch(typeof(Eremite.Controller.Generator.GameLoader), nameof(Eremite.Controller.Generator.GameLoader.CreateLake)), HarmonyPrefix]
    private static void LoaderLakeBefore(LakeState state, out SameLooks.Saved __state) => __state = SameLooks.Begin(4, state.position);

    [HarmonyPatch(typeof(Eremite.Controller.Generator.GameLoader), nameof(Eremite.Controller.Generator.GameLoader.CreateLake)), HarmonyFinalizer]
    private static void LoaderLakeAfter(SameLooks.Saved __state) => SameLooks.End(__state);

    [HarmonyPatch(typeof(Eremite.Controller.Generator.GameLoader), nameof(Eremite.Controller.Generator.GameLoader.CreateSpring)), HarmonyPrefix]
    private static void LoaderSpringBefore(SpringState state, out SameLooks.Saved __state) => __state = SameLooks.Begin(5, state.position);

    [HarmonyPatch(typeof(Eremite.Controller.Generator.GameLoader), nameof(Eremite.Controller.Generator.GameLoader.CreateSpring)), HarmonyFinalizer]
    private static void LoaderSpringAfter(SameLooks.Saved __state) => SameLooks.End(__state);
}
