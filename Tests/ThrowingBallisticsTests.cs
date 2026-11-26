using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;

namespace WarfareTweaks.Tests;

internal static partial class Program
{
    private static void RegisterThrowingBallisticsTests()
    {
        Run("runtime: Axes increases both velocity bounds and narrows spread", () =>
        {
            foreach (var (skillFactor, multiplier) in new[] { (-0.1f, 1f), (0f, 1f), (0.5f, 1.5f), (1f, 2f), (1.1f, 2f) })
            {
                object?[] args = { skillFactor, 20f, 8f, 6f };
                Invoke("WarfareSkillCompat", "ScaleThrowingBallistics", args);
                Equal(20f * multiplier, args[1]);
                Equal(8f * multiplier, args[2]);
                Equal(6f / multiplier, args[3]);
            }
        });
        Run("metadata: flight scaling runs once before the burst samples projectile spread", () =>
        {
            Type attack = Assembly.Load("assembly_valheim").GetType("Attack", true)!;
            MethodInfo burst = attack.GetMethod("FireProjectileBurst", BindingFlags.Instance | BindingFlags.NonPublic)!;
            object original = GetOriginalInstructions(burst);
            object[] patched = ((IEnumerable)Invoke("WarfareSkillCompat", "ScaleThrowingBallisticsTranspiler", original)!).Cast<object>().ToArray();
            FieldInfo operand = patched[0].GetType().GetField("operand")!;
            FieldInfo opcode = patched[0].GetType().GetField("opcode")!;
            string?[] calls = patched.Select(instruction => (operand.GetValue(instruction) as MethodInfo)?.Name).ToArray();
            int scaling = Array.IndexOf(calls, "ApplyLocalThrowingBallistics");
            Check(scaling >= 5 && scaling == Array.LastIndexOf(calls, "ApplyLocalThrowingBallistics"),
                "Expected exactly one flight scaling call.");
            Equal("GetProjectileSpawnPoint", calls[scaling - 5]);
            string[] flightFields = { "m_projectileVel", "m_projectileVelMin", "m_projectileAccuracy" };
            for (int i = 0; i < flightFields.Length; i++)
            {
                int initialRead = Array.FindIndex(patched, ins => (operand.GetValue(ins) as FieldInfo)?.Name == flightFields[i]);
                int expectedSlot = LocalSlot(patched[initialRead + 1], true);
                Equal(expectedSlot, LocalSlot(patched[scaling - 3 + i], false));
            }
            Check(Array.IndexOf(calls, "Range") > scaling && Array.IndexOf(calls, "Setup") > scaling,
                "Expected the burst to sample its flight values and initialize projectiles after scaling.");

            int LocalSlot(object instruction, bool store)
            {
                var op = (OpCode)opcode.GetValue(instruction)!;
                if (store && op.Value >= OpCodes.Stloc_0.Value && op.Value <= OpCodes.Stloc_3.Value)
                    return op.Value - OpCodes.Stloc_0.Value;
                Check(store ? op == OpCodes.Stloc || op == OpCodes.Stloc_S : op == OpCodes.Ldloca || op == OpCodes.Ldloca_S,
                    $"Unexpected local access {op}.");
                object value = operand.GetValue(instruction)!;
                return value is LocalVariableInfo local ? local.LocalIndex : Convert.ToInt32(value);
            }
        });
    }

    private static object GetOriginalInstructions(MethodInfo method)
    {
        // Read the body from disk. Harmony's public GetOriginalInstructions also starts
        // its native detour backend, which is unavailable on the test harness's .NET host.
        Type assemblyDefinition = Assembly.Load("Mono.Cecil").GetType("Mono.Cecil.AssemblyDefinition", true)!;
        using var definition = (IDisposable)assemblyDefinition.GetMethod("ReadAssembly", new[] { typeof(string) })!
            .Invoke(null, new object[] { method.Module.Assembly.Location })!;
        dynamic module = ((dynamic)definition).MainModule;
        dynamic body = module.LookupToken(method.MetadataToken).Body;
        Type manipulator = Assembly.Load("0Harmony").GetType("HarmonyLib.Internal.Patching.ILManipulator", true)!;
        object reader = Activator.CreateInstance(manipulator, (object)body, false)!;
        var generator = new DynamicMethod("ReadInstructions", typeof(void), Type.EmptyTypes).GetILGenerator();
        return manipulator.GetMethod("GetInstructions", new[] { typeof(ILGenerator), typeof(MethodBase) })!
            .Invoke(reader, new object[] { generator, method })!;
    }
}
