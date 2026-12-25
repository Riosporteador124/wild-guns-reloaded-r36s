using System;
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

class PatchManagedProgram
{
    static bool IsIntConst(OpCode op)
    {
        return op == OpCodes.Ldc_I4 || op == OpCodes.Ldc_I4_S ||
               op == OpCodes.Ldc_I4_0 || op == OpCodes.Ldc_I4_1 || op == OpCodes.Ldc_I4_2 ||
               op == OpCodes.Ldc_I4_3 || op == OpCodes.Ldc_I4_4 || op == OpCodes.Ldc_I4_5 ||
               op == OpCodes.Ldc_I4_6 || op == OpCodes.Ldc_I4_7 || op == OpCodes.Ldc_I4_8 ||
               op == OpCodes.Ldc_I4_M1;
    }

    static VariableDefinition GetStlocVar(MethodBody body, Instruction ins)
    {
        if (ins.OpCode == OpCodes.Stloc_0) return body.Variables[0];
        if (ins.OpCode == OpCodes.Stloc_1) return body.Variables[1];
        if (ins.OpCode == OpCodes.Stloc_2) return body.Variables[2];
        if (ins.OpCode == OpCodes.Stloc_3) return body.Variables[3];
        if (ins.OpCode == OpCodes.Stloc || ins.OpCode == OpCodes.Stloc_S)
            return (VariableDefinition)ins.Operand;
        return null;
    }

    static void RedirectTargets(MethodBody body, Instruction oldTarget, Instruction newTarget)
    {
        foreach (var ins in body.Instructions)
        {
            if (ins.Operand == oldTarget) ins.Operand = newTarget;
            else if (ins.Operand is Instruction[])
            {
                var arr = (Instruction[])ins.Operand;
                for (int i = 0; i < arr.Length; i++)
                    if (arr[i] == oldTarget) arr[i] = newTarget;
            }
        }
        foreach (var eh in body.ExceptionHandlers)
        {
            if (eh.TryStart == oldTarget) eh.TryStart = newTarget;
            if (eh.TryEnd == oldTarget) eh.TryEnd = newTarget;
            if (eh.HandlerStart == oldTarget) eh.HandlerStart = newTarget;
            if (eh.HandlerEnd == oldTarget) eh.HandlerEnd = newTarget;
            if (eh.FilterStart == oldTarget) eh.FilterStart = newTarget;
        }
    }

    static void WidenShortBranches(MethodBody body)
    {
        foreach (var ins in body.Instructions)
        {
            if (ins.OpCode == OpCodes.Br_S) ins.OpCode = OpCodes.Br;
            else if (ins.OpCode == OpCodes.Brfalse_S) ins.OpCode = OpCodes.Brfalse;
            else if (ins.OpCode == OpCodes.Brtrue_S) ins.OpCode = OpCodes.Brtrue;
            else if (ins.OpCode == OpCodes.Beq_S) ins.OpCode = OpCodes.Beq;
            else if (ins.OpCode == OpCodes.Bne_Un_S) ins.OpCode = OpCodes.Bne_Un;
            else if (ins.OpCode == OpCodes.Blt_S) ins.OpCode = OpCodes.Blt;
            else if (ins.OpCode == OpCodes.Ble_S) ins.OpCode = OpCodes.Ble;
            else if (ins.OpCode == OpCodes.Bgt_S) ins.OpCode = OpCodes.Bgt;
            else if (ins.OpCode == OpCodes.Bge_S) ins.OpCode = OpCodes.Bge;
            else if (ins.OpCode == OpCodes.Blt_Un_S) ins.OpCode = OpCodes.Blt_Un;
            else if (ins.OpCode == OpCodes.Ble_Un_S) ins.OpCode = OpCodes.Ble_Un;
            else if (ins.OpCode == OpCodes.Bgt_Un_S) ins.OpCode = OpCodes.Bgt_Un;
            else if (ins.OpCode == OpCodes.Bge_Un_S) ins.OpCode = OpCodes.Bge_Un;
            else if (ins.OpCode == OpCodes.Leave_S) ins.OpCode = OpCodes.Leave;
        }
    }

    static IEnumerable<TypeDefinition> AllTypes(ModuleDefinition mod)
    {
        var stack = new Stack<TypeDefinition>(mod.Types);
        while (stack.Count > 0)
        {
            var t = stack.Pop();
            yield return t;
            foreach (var nt in t.NestedTypes) stack.Push(nt);
        }
    }

    static void Main(string[] args)
    {
        if (args.Length != 3) throw new ArgumentException("Expected game DLL, local-platform DLL, output DLL");
        using (var game = ModuleDefinition.ReadModule(args[0]))
        using (var helper = ModuleDefinition.ReadModule(args[1]))
        {
            var local = helper.Types.Single(type => type.Name == "LocalPlatform");

            Func<string, string, MethodDefinition> GameMethod = (type, method) =>
                game.Types.Single(t => t.Name == type).Methods.Single(m => m.Name == method);

            Func<string, MethodReference> LocalMethod = name =>
                game.ImportReference(local.Methods.Single(m => m.Name == name));

            Action<string, string, string, string, string> Replace = (type, method, declaringType, called, replacement) =>
            {
                var body = GameMethod(type, method).Body;
                var instruction = body.Instructions.FirstOrDefault(i => i.OpCode == OpCodes.Call && i.Operand is MethodReference &&
                    ((MethodReference)i.Operand).DeclaringType.FullName == declaringType && ((MethodReference)i.Operand).Name == called);
                if (instruction == null) return;
                var source = (MethodReference)instruction.Operand;
                var target = LocalMethod(replacement);
                if (source.HasThis || target.HasThis || source.ReturnType.FullName != target.ReturnType.FullName ||
                    !source.Parameters.Select(p => p.ParameterType.FullName).SequenceEqual(target.Parameters.Select(p => p.ParameterType.FullName)))
                    throw new InvalidOperationException("Signature mismatch for " + source.FullName);
                instruction.Operand = target;
            };

            Func<string, string, string, int> ReplaceAllCalls = (declaringType, called, replacement) =>
            {
                var target = LocalMethod(replacement);
                int count = 0;
                foreach (var t in AllTypes(game))
                {
                    if (t.Namespace.StartsWith("Steamworks")) continue;
                    foreach (var m in t.Methods.Where(x => x.HasBody))
                    {
                        foreach (var ins in m.Body.Instructions)
                        {
                            if ((ins.OpCode == OpCodes.Call || ins.OpCode == OpCodes.Callvirt) && ins.Operand is MethodReference)
                            {
                                var src = (MethodReference)ins.Operand;
                                if (src.DeclaringType.FullName == declaringType && src.Name == called)
                                {
                                    if (src.HasThis || target.HasThis || src.ReturnType.FullName != target.ReturnType.FullName ||
                                        !src.Parameters.Select(p => p.ParameterType.FullName).SequenceEqual(target.Parameters.Select(p => p.ParameterType.FullName)))
                                        throw new InvalidOperationException("Signature mismatch in ReplaceAllCalls for " + src.FullName);
                                    ins.OpCode = OpCodes.Call;
                                    ins.Operand = target;
                                    count++;
                                }
                            }
                        }
                    }
                }
                return count;
            };

            Action<string, string, string> Prepend = (type, method, target) =>
            {
                var body = GameMethod(type, method).Body;
                if (body.Instructions.Any(i => i.Operand is MethodReference && ((MethodReference)i.Operand).DeclaringType.Name == "LocalPlatform" && ((MethodReference)i.Operand).Name == target))
                    return;
                body.GetILProcessor().InsertBefore(body.Instructions[0], Instruction.Create(OpCodes.Call, LocalMethod(target)));
            };

            Action<string> ReuseRendererMesh = renderer =>
            {
                var method = GameMethod(renderer, "LateUpdate");
                var body = method.Body;
                var il = body.GetILProcessor();
                WidenShortBranches(body);

                var geometry = body.Variables.Single(v => v.VariableType.FullName == "UnityEngine.Mesh");
                var meshField = method.DeclaringType.Fields.FirstOrDefault(f => f.Name == "portMesh");
                if (meshField == null)
                {
                    meshField = new FieldDefinition("portMesh", FieldAttributes.Private, geometry.VariableType);
                    method.DeclaringType.Fields.Add(meshField);
                }

                var create = body.Instructions.FirstOrDefault(i => i.OpCode == OpCodes.Newobj && i.Operand is MethodReference &&
                    ((MethodReference)i.Operand).DeclaringType.FullName == "UnityEngine.Mesh");
                if (create != null)
                {
                    create.OpCode = OpCodes.Ldarg_0;
                    create.Operand = null;
                    var address = Instruction.Create(OpCodes.Ldflda, meshField);
                    il.InsertAfter(create, address);
                    il.InsertAfter(address, Instruction.Create(OpCodes.Call, LocalMethod("ReuseMesh")));
                }

                var mfTypeRef = body.Instructions
                    .Select(i => i.Operand as GenericInstanceMethod)
                    .Where(g => g != null && g.Name == "GetComponent" && g.GenericArguments.Count == 1 && g.GenericArguments[0].FullName == "UnityEngine.MeshFilter")
                    .Select(g => g.GenericArguments[0])
                    .FirstOrDefault();
                var filterField = method.DeclaringType.Fields.FirstOrDefault(f => f.Name == "portFilter");
                if (filterField == null)
                {
                    if (mfTypeRef == null)
                    {
                        var onDisableMethod = GameMethod(renderer, "OnDisable");
                        mfTypeRef = onDisableMethod.Body.Instructions
                            .Select(i => i.Operand as GenericInstanceMethod)
                            .Where(g => g != null && g.Name == "GetComponent" && g.GenericArguments.Count == 1 && g.GenericArguments[0].FullName == "UnityEngine.MeshFilter")
                            .Select(g => g.GenericArguments[0])
                            .First();
                    }
                    filterField = new FieldDefinition("portFilter", FieldAttributes.Private, mfTypeRef);
                    method.DeclaringType.Fields.Add(filterField);
                }
                var boundField = method.DeclaringType.Fields.FirstOrDefault(f => f.Name == "portMeshBound");
                if (boundField == null)
                {
                    boundField = new FieldDefinition("portMeshBound", FieldAttributes.Private, game.TypeSystem.Boolean);
                    method.DeclaringType.Fields.Add(boundField);
                }

                if (!body.Instructions.Any(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "BindPortMesh"))
                {
                    var setTriangles = body.Instructions.Single(i => i.OpCode == OpCodes.Callvirt && i.Operand is MethodReference &&
                        ((MethodReference)i.Operand).DeclaringType.FullName == "UnityEngine.Mesh" && ((MethodReference)i.Operand).Name == "set_triangles");
                    var assign = body.Instructions.Single(i => i.Operand is MethodReference && (
                        (i.OpCode == OpCodes.Callvirt && ((MethodReference)i.Operand).DeclaringType.FullName == "UnityEngine.MeshFilter" && ((MethodReference)i.Operand).Name == "set_sharedMesh") ||
                        (i.OpCode == OpCodes.Call && ((MethodReference)i.Operand).DeclaringType.Name == "LocalPlatform" && ((MethodReference)i.Operand).Name == "AssignMesh")));
                    var afterAssign = assign.Next;
                    var toRemove = new List<Instruction>();
                    for (var cur = setTriangles.Next; cur != null && cur != afterAssign; cur = cur.Next)
                        toRemove.Add(cur);
                    foreach (var ins in toRemove) il.Remove(ins);
                    il.InsertBefore(afterAssign, Instruction.Create(OpCodes.Ldarg_0));
                    il.InsertBefore(afterAssign, Instruction.Create(OpCodes.Ldarg_0));
                    il.InsertBefore(afterAssign, Instruction.Create(OpCodes.Ldflda, filterField));
                    il.InsertBefore(afterAssign, Instruction.Create(OpCodes.Ldarg_0));
                    il.InsertBefore(afterAssign, Instruction.Create(OpCodes.Ldflda, boundField));
                    il.InsertBefore(afterAssign, Instruction.Create(OpCodes.Ldloc, geometry));
                    il.InsertBefore(afterAssign, Instruction.Create(OpCodes.Call, LocalMethod("BindPortMesh")));
                }

                var onDisable = GameMethod(renderer, "OnDisable");
                if (!onDisable.Body.Instructions.Any(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "ClearPortMesh"))
                {
                    onDisable.Body = new MethodBody(onDisable);
                    var dil = onDisable.Body.GetILProcessor();
                    dil.Emit(OpCodes.Ldarg_0);
                    dil.Emit(OpCodes.Ldarg_0);
                    dil.Emit(OpCodes.Ldflda, filterField);
                    dil.Emit(OpCodes.Ldarg_0);
                    dil.Emit(OpCodes.Ldflda, meshField);
                    dil.Emit(OpCodes.Ldarg_0);
                    dil.Emit(OpCodes.Ldflda, boundField);
                    dil.Emit(OpCodes.Call, LocalMethod("ClearPortMesh"));
                    dil.Emit(OpCodes.Ret);
                }
            };

            // ---- 1. Core v1 platform & crash-safety patches (idempotent) ----
            Replace("SteamManager", "Awake", "Steamworks.SteamAPI", "Init", "SteamAvailable");
            Replace("SteamManager", "Awake", "Steamworks.Packsize", "Test", "AlwaysTrue");
            Replace("SteamManager", "Awake", "Steamworks.DllCheck", "Test", "AlwaysTrue");
            Replace("Common", "Start", "Steamworks.SteamApps", "GetCurrentGameLanguage", "GameLanguage");
            foreach (var method in new[] { "FileExists", "GetFileSize", "FileRead" })
                Replace("SaveDataSys_Steam", "Load", "Steamworks.SteamRemoteStorage", method, method);
            foreach (var method in new[] { "GetQuota", "FileWrite" })
                Replace("SaveDataSys_Steam", "Save", "Steamworks.SteamRemoteStorage", method, method);
            Replace("NetSys_Dummy", "SaveScoreBoard", "System.IO.File", "WriteAllBytes", "WriteScoreBoard");
            Replace("NetSys_Dummy", "LoadScoreBoard", "System.IO.File", "ReadAllBytes", "ReadScoreBoard");

            // v4 CRITICAL CRASH FIX: neutralize ALL unguarded SteamUserStats calls (all 8 bosses GoDead, Bullet, Doris, Score!)
            int achFixed = ReplaceAllCalls("Steamworks.SteamUserStats", "SetAchievement", "SetAchievement");
            int resetFixed = ReplaceAllCalls("Steamworks.SteamUserStats", "ResetAllStats", "ResetAllStats");

            // v4 CRASH/VIEWPORT FIX: neutralize Screen.SetResolution in DisplayMenu & guard empty Screen.resolutions
            int resFixed = ReplaceAllCalls("UnityEngine.Screen", "SetResolution", "IgnoreSetResolution");
            Replace("DisplayMenu", "UpdateResolutions", "UnityEngine.Screen", "get_resolutions", "SafeResolutions");

            // Preserve MainCamera's original framing calculation for the world.
            // Replace only its letterbox viewport with a full viewport and fixed projection aspect.
            var cameraUpdate = GameMethod("MainCamera", "Update");
            var cameraBody = cameraUpdate.Body;
            bool fullscreenInstalled = cameraBody.Instructions.Any(i => i.Operand is MethodReference &&
                ((MethodReference)i.Operand).DeclaringType.Name == "LocalPlatform" &&
                ((MethodReference)i.Operand).Name == "ApplyFullscreen");
            if (!fullscreenInstalled)
            {
                var instructions = cameraBody.Instructions;
                int endOfFraming = instructions.Select((ins, index) => new { ins, index }).Single(x =>
                    x.ins.Operand is MethodReference &&
                    ((MethodReference)x.ins.Operand).FullName ==
                    "System.Void UnityEngine.Camera::set_orthographicSize(System.Single)").index;
                int letterboxCalls = instructions.Count(i => i.Operand is MethodReference &&
                    ((MethodReference)i.Operand).FullName ==
                    "System.Void UnityEngine.Camera::set_rect(UnityEngine.Rect)");
                if (letterboxCalls != 2 || cameraBody.HasExceptionHandlers ||
                    instructions.Take(endOfFraming + 1).Any(i => i.Operand is Instruction || i.Operand is Instruction[]))
                    throw new InvalidOperationException("Unexpected MainCamera.Update layout");
                var cam = cameraUpdate.DeclaringType;
                var il = cameraBody.GetILProcessor();
                while (instructions.Count > endOfFraming + 1)
                    il.Remove(instructions[instructions.Count - 1]);
                foreach (string field in new[] { "cam", "width", "height" })
                {
                    il.Emit(OpCodes.Ldarg_0);
                    il.Emit(OpCodes.Ldfld, cam.Fields.Single(f => f.Name == field));
                }
                il.Emit(OpCodes.Call, LocalMethod("ApplyFullscreen"));
                il.Emit(OpCodes.Ret);
                Console.WriteLine("[wildguns/opt] MainCamera: full panel, original projection");
            }
            var preview = GameMethod("DisplayMenu", "Start").Body;
            if (!preview.Instructions.Any(i => i.Operand is MethodReference &&
                ((MethodReference)i.Operand).DeclaringType.Name == "LocalPlatform" &&
                ((MethodReference)i.Operand).Name == "HideDisplayPreviewBars"))
            {
                var transform = AllTypes(game).SelectMany(t => t.Methods).Where(m => m.HasBody)
                    .SelectMany(m => m.Body.Instructions).Select(i => i.Operand as MethodReference)
                    .First(m => m != null && m.FullName ==
                        "UnityEngine.Transform UnityEngine.Component::get_transform()");
                var first = preview.Instructions[0];
                var il = preview.GetILProcessor();
                il.InsertBefore(first, Instruction.Create(OpCodes.Ldarg_0));
                il.InsertBefore(first, Instruction.Create(OpCodes.Call, transform));
                il.InsertBefore(first, Instruction.Create(OpCodes.Call, LocalMethod("HideDisplayPreviewBars")));
            }
            // Old Windows display preferences can shrink the compositing quad
            // even with a full viewport. Keep its authored 480×270 scale.
            var refresh = GameMethod("Common", "Refresh").Body;
            foreach (var axis in new[] { new { Suffix = "X", Size = 480f },
                                        new { Suffix = "Y", Size = 270f } })
            {
                var scale = refresh.Instructions.Single(i => i.Operand is MethodReference &&
                    ((MethodReference)i.Operand).DeclaringType.Name == "wgTransformExtension" &&
                    ((MethodReference)i.Operand).Name == "SetLocalScl" + axis.Suffix).Previous;
                bool alreadyFull = scale.OpCode == OpCodes.Ldc_R4 && (float)scale.Operand == axis.Size;
                var expected = axis.Suffix == "X" ? OpCodes.Ldloc_0 : OpCodes.Ldloc_1;
                if (alreadyFull) continue;
                if (scale.OpCode != expected)
                    throw new InvalidOperationException("Unexpected display quad scale in Common.Refresh");
                scale.OpCode = OpCodes.Ldc_R4;
                scale.Operand = axis.Size;
            }

            var factory = GameMethod("NetSys", "Create").Body.Instructions.Single(i => i.OpCode == OpCodes.Newobj);
            if (((MethodReference)factory.Operand).DeclaringType.Name == "NetSys_Steam")
            {
                factory.Operand = GameMethod("NetSys_Dummy", ".ctor");
                var sampleScores = game.Types.Single(t => t.Name == "NetSys_Dummy").NestedTypes
                    .Single(t => t.Name == "DummyScoreBoard").Methods.Single(m => m.Name == "ResetAsSampleData");
                sampleScores.Body = new MethodBody(sampleScores);
                sampleScores.Body.GetILProcessor().Emit(OpCodes.Ret);
                var name = GameMethod("NetSys_Dummy", "GetOnlineId").Body.Instructions.Single(i => i.OpCode == OpCodes.Ldstr);
                name.Operand = "LOCAL";
            }

            var settings = GameMethod("MenuPanelA", "RefreshSub").Body.Instructions.Where(i => i.OpCode == OpCodes.Ldelem_Ref).ToArray();
            if (settings.Length == 2)
            {
                foreach (var setting in settings)
                {
                    setting.OpCode = OpCodes.Call;
                    setting.Operand = LocalMethod("MenuValue");
                }
            }

            // ---- 2. Renderer mesh reuse + cached Material/PropertyID + Ascii buffer reuse ----
            ReuseRendererMesh("SFCGSpriteRenderer");
            ReuseRendererMesh("SFCGAsciiRenderer");

            // v4 SFCGSpriteRenderer cached Material + Shader.PropertyToID
            var sprType = game.Types.Single(t => t.Name == "SFCGSpriteRenderer");
            var sprLate = sprType.Methods.Single(m => m.Name == "LateUpdate");
            if (!sprLate.Body.Instructions.Any(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "ApplySpriteDamage"))
            {
                var body = sprLate.Body;
                var il = body.GetILProcessor();
                WidenShortBranches(body);
                var getMatRef = body.Instructions
                    .Where(i => i.OpCode == OpCodes.Callvirt && i.Operand is MethodReference &&
                        ((MethodReference)i.Operand).DeclaringType.FullName == "UnityEngine.Renderer" &&
                        ((MethodReference)i.Operand).Name == "get_material")
                    .Select(i => (MethodReference)i.Operand)
                    .First();
                var matField = sprType.Fields.FirstOrDefault(f => f.Name == "portMat");
                if (matField == null)
                {
                    matField = new FieldDefinition("portMat", FieldAttributes.Private, getMatRef.ReturnType);
                    sprType.Fields.Add(matField);
                }
                var fRenderer = sprType.Fields.Single(f => f.Name == "m_Renderer");
                var fDmg = sprType.Fields.Single(f => f.Name == "m_Dmg");
                var fDmgPos = sprType.Fields.Single(f => f.Name == "m_DmgPos");
                var fDying = sprType.Fields.Single(f => f.Name == "m_Dying");
                var fShibire = sprType.Fields.Single(f => f.Name == "m_Shibire");
                var fAtb = sprType.Fields.Single(f => f.Name == "m_Atb");
                var fOldAtbBank = sprType.Fields.Single(f => f.Name == "m_OldAtbBank");
                var fAtbBank = sprType.Fields.Single(f => f.Name == "m_AtbBank");

                // Replace damage SetFloat/SetVector block (between stfld m_OldDying and after SetFloat("_Shibire"))
                var stOldDying = body.Instructions.Single(i => i.OpCode == OpCodes.Stfld && i.Operand is FieldReference && ((FieldReference)i.Operand).Name == "m_OldDying");
                var shibireStr = body.Instructions.Single(i => i.OpCode == OpCodes.Ldstr && (string)i.Operand == "_Shibire");
                var shibireCall = shibireStr.Next.Next.Next; // ldarg.0, ldfld m_Shibire, callvirt SetFloat
                if (!(shibireCall.Operand is MethodReference) || ((MethodReference)shibireCall.Operand).Name != "SetFloat")
                    throw new InvalidOperationException("Unexpected _Shibire block in SFCGSpriteRenderer.LateUpdate");
                var afterDmg = shibireCall.Next;
                var remDmg = new List<Instruction>();
                for (var cur = stOldDying.Next; cur != null && cur != afterDmg; cur = cur.Next) remDmg.Add(cur);
                foreach (var ins in remDmg) il.Remove(ins);
                il.InsertBefore(afterDmg, Instruction.Create(OpCodes.Ldarg_0));
                il.InsertBefore(afterDmg, Instruction.Create(OpCodes.Ldfld, fRenderer));
                il.InsertBefore(afterDmg, Instruction.Create(OpCodes.Ldarg_0));
                il.InsertBefore(afterDmg, Instruction.Create(OpCodes.Ldflda, matField));
                il.InsertBefore(afterDmg, Instruction.Create(OpCodes.Ldarg_0));
                il.InsertBefore(afterDmg, Instruction.Create(OpCodes.Ldfld, fDmg));
                il.InsertBefore(afterDmg, Instruction.Create(OpCodes.Ldarg_0));
                il.InsertBefore(afterDmg, Instruction.Create(OpCodes.Ldfld, fDmgPos));
                il.InsertBefore(afterDmg, Instruction.Create(OpCodes.Ldarg_0));
                il.InsertBefore(afterDmg, Instruction.Create(OpCodes.Ldfld, fDying));
                il.InsertBefore(afterDmg, Instruction.Create(OpCodes.Ldarg_0));
                il.InsertBefore(afterDmg, Instruction.Create(OpCodes.Ldfld, fShibire));
                il.InsertBefore(afterDmg, Instruction.Create(OpCodes.Call, LocalMethod("ApplySpriteDamage")));

                // Replace _Atb / _AtbBank SetInt block (between stfld m_OldAtb and ret)
                var stOldAtb = body.Instructions.Single(i => i.OpCode == OpCodes.Stfld && i.Operand is FieldReference && ((FieldReference)i.Operand).Name == "m_OldAtb");
                var retIns = body.Instructions[body.Instructions.Count - 1];
                var remAtb = new List<Instruction>();
                for (var cur = stOldAtb.Next; cur != null && cur != retIns; cur = cur.Next) remAtb.Add(cur);
                foreach (var ins in remAtb) il.Remove(ins);
                il.InsertBefore(retIns, Instruction.Create(OpCodes.Ldarg_0));
                il.InsertBefore(retIns, Instruction.Create(OpCodes.Ldarg_0));
                il.InsertBefore(retIns, Instruction.Create(OpCodes.Ldfld, fAtbBank));
                il.InsertBefore(retIns, Instruction.Create(OpCodes.Stfld, fOldAtbBank));
                il.InsertBefore(retIns, Instruction.Create(OpCodes.Ldarg_0));
                il.InsertBefore(retIns, Instruction.Create(OpCodes.Ldfld, fRenderer));
                il.InsertBefore(retIns, Instruction.Create(OpCodes.Ldarg_0));
                il.InsertBefore(retIns, Instruction.Create(OpCodes.Ldflda, matField));
                il.InsertBefore(retIns, Instruction.Create(OpCodes.Ldarg_0));
                il.InsertBefore(retIns, Instruction.Create(OpCodes.Ldfld, fAtb));
                il.InsertBefore(retIns, Instruction.Create(OpCodes.Ldarg_0));
                il.InsertBefore(retIns, Instruction.Create(OpCodes.Ldfld, fAtbBank));
                il.InsertBefore(retIns, Instruction.Create(OpCodes.Call, LocalMethod("ApplySpriteAtb")));
            }

            // v4 SFCGAsciiRenderer zero-GC buffer reuse (Vector3[], Vector2[], int[])
            var ascType = game.Types.Single(t => t.Name == "SFCGAsciiRenderer");
            var ascLate = ascType.Methods.Single(m => m.Name == "LateUpdate");
            if (!ascLate.Body.Instructions.Any(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "ReuseVec3"))
            {
                var body = ascLate.Body;
                var il = body.GetILProcessor();
                WidenShortBranches(body);
                var v3Type = body.Variables.Single(v => v.VariableType.FullName == "UnityEngine.Vector3[]").VariableType;
                var v2Type = body.Variables.Single(v => v.VariableType.FullName == "UnityEngine.Vector2[]").VariableType;
                var i32Type = body.Variables.Single(v => v.VariableType.FullName == "System.Int32[]").VariableType;
                var fVerts = new FieldDefinition("portVerts", FieldAttributes.Private, v3Type);
                var fUvs = new FieldDefinition("portUvs", FieldAttributes.Private, v2Type);
                var fTris = new FieldDefinition("portTris", FieldAttributes.Private, i32Type);
                ascType.Fields.Add(fVerts);
                ascType.Fields.Add(fUvs);
                ascType.Fields.Add(fTris);

                Action<string, FieldDefinition, string> PatchNewArr = (elemTypeName, fieldDef, helperName) =>
                {
                    var na = body.Instructions.FirstOrDefault(i => i.OpCode == OpCodes.Newarr &&
                        i.Operand is TypeReference && ((TypeReference)i.Operand).FullName == elemTypeName);
                    if (na == null) return;
                    il.InsertBefore(na, Instruction.Create(OpCodes.Ldarg_0));
                    il.InsertBefore(na, Instruction.Create(OpCodes.Ldflda, fieldDef));
                    na.OpCode = OpCodes.Call;
                    na.Operand = LocalMethod(helperName);
                };
                PatchNewArr("UnityEngine.Vector3", fVerts, "ReuseVec3");
                PatchNewArr("UnityEngine.Vector2", fUvs, "ReuseVec2");
                PatchNewArr("System.Int32", fTris, "ReuseInts");
            }

            // ---- 3. Bloom optimization ----
            var bloomMethod = GameMethod("SFCPixelBloom", "OnRenderImage");
            var bloomBody = bloomMethod.Body;
            var bloomIl = bloomBody.GetILProcessor();
            if (!bloomBody.Instructions.Any(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "BloomPasses"))
            {
                var loopCount = bloomBody.Instructions.Single(i => i.Operand is FieldReference && ((FieldReference)i.Operand).Name == "bloomBlurIterations" &&
                    i.OpCode == OpCodes.Ldfld && i.Next.OpCode == OpCodes.Blt);
                bloomIl.InsertAfter(loopCount, Instruction.Create(OpCodes.Call, LocalMethod("BloomPasses")));
            }
            if (!bloomBody.Instructions.Any(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "HandleBloom"))
            {
                var first = bloomBody.Instructions[0];
                bloomIl.InsertBefore(first, Instruction.Create(OpCodes.Ldarg_0));
                bloomIl.InsertBefore(first, Instruction.Create(OpCodes.Ldarg_1));
                bloomIl.InsertBefore(first, Instruction.Create(OpCodes.Ldarg_2));
                bloomIl.InsertBefore(first, Instruction.Create(OpCodes.Call, LocalMethod("HandleBloom")));
                bloomIl.InsertBefore(first, Instruction.Create(OpCodes.Brfalse, first));
                bloomIl.InsertBefore(first, Instruction.Create(OpCodes.Ret));
            }

            // ---- 4. Palette optimization ----
            var palType = game.Types.Single(t => t.Name == "wgObjPaletteAnm");
            var fTarget = palType.Fields.Single(f => f.Name == "m_TargetTex");
            var fSource = palType.Fields.Single(f => f.Name == "m_SorceTex");
            var fMat = palType.Fields.Single(f => f.Name == "m_SFCDrawTextureMaterial");

            var copyTex = palType.Methods.Single(m => m.Name == "CopyTex");
            if (!copyTex.Body.Instructions.Any(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "SkipRedundantCopyTex"))
            {
                var il = copyTex.Body.GetILProcessor();
                var first = copyTex.Body.Instructions[0];
                il.InsertBefore(first, Instruction.Create(OpCodes.Ldarg_0));
                il.InsertBefore(first, Instruction.Create(OpCodes.Ldfld, fTarget));
                il.InsertBefore(first, Instruction.Create(OpCodes.Ldarg_0));
                il.InsertBefore(first, Instruction.Create(OpCodes.Ldfld, fSource));
                il.InsertBefore(first, Instruction.Create(OpCodes.Ldarg_1));
                il.InsertBefore(first, Instruction.Create(OpCodes.Ldarg_2));
                il.InsertBefore(first, Instruction.Create(OpCodes.Ldarg_3));
                il.InsertBefore(first, Instruction.Create(OpCodes.Ldarg_S, copyTex.Parameters[3]));
                il.InsertBefore(first, Instruction.Create(OpCodes.Ldarg_S, copyTex.Parameters[4]));
                il.InsertBefore(first, Instruction.Create(OpCodes.Call, LocalMethod("SkipRedundantCopyTex")));
                il.InsertBefore(first, Instruction.Create(OpCodes.Brfalse, first));
                il.InsertBefore(first, Instruction.Create(OpCodes.Ret));
            }

            var copyBlend = palType.Methods.Single(m => m.Name == "CopyTexBlend");
            if (!copyBlend.Body.Instructions.Any(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "FastCopyTexBlend"))
            {
                var il = copyBlend.Body.GetILProcessor();
                var first = copyBlend.Body.Instructions[0];
                il.InsertBefore(first, Instruction.Create(OpCodes.Ldarg_0));
                il.InsertBefore(first, Instruction.Create(OpCodes.Ldfld, fTarget));
                il.InsertBefore(first, Instruction.Create(OpCodes.Ldarg_0));
                il.InsertBefore(first, Instruction.Create(OpCodes.Ldfld, fSource));
                il.InsertBefore(first, Instruction.Create(OpCodes.Ldarg_0));
                il.InsertBefore(first, Instruction.Create(OpCodes.Ldfld, fMat));
                il.InsertBefore(first, Instruction.Create(OpCodes.Ldarg_1));
                il.InsertBefore(first, Instruction.Create(OpCodes.Ldarg_2));
                il.InsertBefore(first, Instruction.Create(OpCodes.Ldarg_3));
                il.InsertBefore(first, Instruction.Create(OpCodes.Ldarg_S, copyBlend.Parameters[3]));
                il.InsertBefore(first, Instruction.Create(OpCodes.Ldarg_S, copyBlend.Parameters[4]));
                il.InsertBefore(first, Instruction.Create(OpCodes.Ldarg_S, copyBlend.Parameters[5]));
                il.InsertBefore(first, Instruction.Create(OpCodes.Ldarg_S, copyBlend.Parameters[6]));
                il.InsertBefore(first, Instruction.Create(OpCodes.Ldarg_S, copyBlend.Parameters[7]));
                il.InsertBefore(first, Instruction.Create(OpCodes.Call, LocalMethod("FastCopyTexBlend")));
                il.InsertBefore(first, Instruction.Create(OpCodes.Brfalse, first));
                il.InsertBefore(first, Instruction.Create(OpCodes.Ret));
            }

            foreach (var invName in new[] { "PSetTex", "InitRenderTexture", "OnDestroy" })
            {
                var invMethod = palType.Methods.Single(m => m.Name == invName);
                if (!invMethod.Body.Instructions.Any(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "InvalidatePaletteCache"))
                {
                    var il = invMethod.Body.GetILProcessor();
                    var first = invMethod.Body.Instructions[0];
                    il.InsertBefore(first, Instruction.Create(OpCodes.Ldarg_0));
                    il.InsertBefore(first, Instruction.Create(OpCodes.Ldfld, fTarget));
                    il.InsertBefore(first, Instruction.Create(OpCodes.Call, LocalMethod("InvalidatePaletteCache")));
                }
            }

            // ---- 5. Clamp wgObjSys.Update step deltaTime ----
            var objUpdate = GameMethod("wgObjSys", "Update");
            var dtCalls = objUpdate.Body.Instructions.Where(i => i.OpCode == OpCodes.Call && i.Operand is MethodReference &&
                ((MethodReference)i.Operand).DeclaringType.FullName == "UnityEngine.Time" &&
                ((MethodReference)i.Operand).Name == "get_deltaTime").ToList();
            if (dtCalls.Count >= 2)
                dtCalls[1].Operand = LocalMethod("ClampedDeltaTime");

            // ---- 6. wgObjBase._ObjUpdate cached Transform + integer-aligned snap skip ----
            var wgBaseType = game.Types.Single(t => t.Name == "wgObjBase");
            var wgObjUpdate = wgBaseType.Methods.Single(m => m.Name == "_ObjUpdate");
            if (!wgObjUpdate.Body.Instructions.Any(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "SnapPixelPos"))
            {
                var body = wgObjUpdate.Body;
                var il = body.GetILProcessor();
                WidenShortBranches(body);

                var trTypeRef = body.Instructions
                    .Where(i => i.OpCode == OpCodes.Call && i.Operand is MethodReference &&
                        ((MethodReference)i.Operand).DeclaringType.FullName == "UnityEngine.Component" &&
                        ((MethodReference)i.Operand).Name == "get_transform")
                    .Select(i => ((MethodReference)i.Operand).ReturnType)
                    .First();
                var trField = wgBaseType.Fields.FirstOrDefault(f => f.Name == "portTransform");
                if (trField == null)
                {
                    trField = new FieldDefinition("portTransform", FieldAttributes.Private, trTypeRef);
                    wgBaseType.Fields.Add(trField);
                }
                var posBackupField = wgBaseType.Fields.Single(f => f.Name == "m_PosBackUp");

                var applyLoad = body.Instructions.Single(i => i.OpCode == OpCodes.Ldfld && i.Operand is FieldReference &&
                    ((FieldReference)i.Operand).Name == "m_ApplyPosBackUp");
                var applyBranch = applyLoad.Next;
                Instruction firstSetPos = null;
                for (var cur = applyBranch.Next; cur != null; cur = cur.Next)
                {
                    if (cur.OpCode == OpCodes.Callvirt && cur.Operand is MethodReference &&
                        ((MethodReference)cur.Operand).DeclaringType.FullName == "UnityEngine.Transform" &&
                        ((MethodReference)cur.Operand).Name == "set_localPosition")
                    {
                        firstSetPos = cur;
                        break;
                    }
                }
                if (firstSetPos != null)
                {
                    var afterRestore = firstSetPos.Next;
                    var rem1 = new List<Instruction>();
                    for (var cur = applyBranch.Next; cur != null && cur != afterRestore; cur = cur.Next) rem1.Add(cur);
                    foreach (var ins in rem1) il.Remove(ins);
                    il.InsertBefore(afterRestore, Instruction.Create(OpCodes.Ldarg_0));
                    il.InsertBefore(afterRestore, Instruction.Create(OpCodes.Ldarg_0));
                    il.InsertBefore(afterRestore, Instruction.Create(OpCodes.Ldflda, trField));
                    il.InsertBefore(afterRestore, Instruction.Create(OpCodes.Ldarg_0));
                    il.InsertBefore(afterRestore, Instruction.Create(OpCodes.Ldfld, posBackupField));
                    il.InsertBefore(afterRestore, Instruction.Create(OpCodes.Call, LocalMethod("RestorePixelPos")));
                }

                var anmCall = body.Instructions.Single(i => i.OpCode == OpCodes.Callvirt && i.Operand is MethodReference &&
                    ((MethodReference)i.Operand).Name == "_Anm");
                var retIns = body.Instructions[body.Instructions.Count - 1];
                if (retIns.OpCode != OpCodes.Ret) throw new InvalidOperationException("Unexpected tail in wgObjBase._ObjUpdate");
                var rem2 = new List<Instruction>();
                for (var cur = anmCall.Next; cur != null && cur != retIns; cur = cur.Next) rem2.Add(cur);
                foreach (var ins in rem2) il.Remove(ins);
                il.InsertBefore(retIns, Instruction.Create(OpCodes.Ldarg_0));
                il.InsertBefore(retIns, Instruction.Create(OpCodes.Ldarg_0));
                il.InsertBefore(retIns, Instruction.Create(OpCodes.Ldflda, trField));
                il.InsertBefore(retIns, Instruction.Create(OpCodes.Ldarg_0));
                il.InsertBefore(retIns, Instruction.Create(OpCodes.Ldflda, posBackupField));
                il.InsertBefore(retIns, Instruction.Create(OpCodes.Call, LocalMethod("SnapPixelPos")));
            }

            // ---- 7. v4 GLOBAL ZERO-GC StepDelegate[] CACHING ACROSS ALL 86 wgObj*._Step() CLASSES ----
            int stepCached = 0;
            foreach (var t in game.Types)
            {
                if (t.Namespace.StartsWith("Steamworks")) continue;
                var m = t.Methods.FirstOrDefault(x => x.HasBody && x.Name == "_Step");
                if (m == null || t.Fields.Any(f => f.Name == "portStepTbl")) continue;
                var body = m.Body;
                var newArrs = body.Instructions.Where(i => i.OpCode == OpCodes.Newarr && i.Operand is TypeReference &&
                    ((TypeReference)i.Operand).FullName == "wgObjBase/StepDelegate").ToList();
                if (newArrs.Count != 1) continue;
                var newArrIns = newArrs[0];
                var startIns = newArrIns.Previous;
                if (startIns == null || !IsIntConst(startIns.OpCode)) continue;

                // Walk array element initializers strictly up to stloc
                Instruction stlocIns = null;
                VariableDefinition arrVar = null;
                var innerSet = new HashSet<Instruction>();
                bool valid = true;
                for (var cur = newArrIns.Next; cur != null; cur = cur.Next)
                {
                    var v = GetStlocVar(body, cur);
                    if (v != null && v.VariableType.FullName == "wgObjBase/StepDelegate[]")
                    {
                        stlocIns = cur;
                        arrVar = v;
                        innerSet.Add(cur);
                        break;
                    }
                    innerSet.Add(cur);
                    var op = cur.OpCode;
                    bool ok = op == OpCodes.Dup || IsIntConst(op) || op == OpCodes.Ldarg_0 ||
                              op == OpCodes.Ldftn || op == OpCodes.Ldvirtftn || op == OpCodes.Stelem_Ref || op == OpCodes.Ldnull ||
                              (op == OpCodes.Newobj && cur.Operand is MethodReference && ((MethodReference)cur.Operand).DeclaringType.FullName == "wgObjBase/StepDelegate");
                    if (!ok) { valid = false; break; }
                }
                if (!valid || stlocIns == null || arrVar == null) continue;
                innerSet.Add(newArrIns);

                // Ensure no branch enters the middle of the array initializer
                bool midBranch = false;
                foreach (var ins in body.Instructions)
                {
                    if (ins.Operand is Instruction && innerSet.Contains((Instruction)ins.Operand)) { midBranch = true; break; }
                    if (ins.Operand is Instruction[] && ((Instruction[])ins.Operand).Any(x => innerSet.Contains(x))) { midBranch = true; break; }
                }
                if (midBranch) continue;

                WidenShortBranches(body);
                var tblField = new FieldDefinition("portStepTbl", FieldAttributes.Private, arrVar.VariableType);
                t.Fields.Add(tblField);
                var il = body.GetILProcessor();
                var afterIns = stlocIns.Next;

                var checkIns = Instruction.Create(OpCodes.Ldarg_0);
                il.InsertBefore(startIns, checkIns);
                il.InsertBefore(startIns, Instruction.Create(OpCodes.Ldfld, tblField));
                il.InsertBefore(startIns, Instruction.Create(OpCodes.Dup));
                il.InsertBefore(startIns, Instruction.Create(OpCodes.Stloc, arrVar));
                il.InsertBefore(startIns, Instruction.Create(OpCodes.Brtrue, afterIns));
                RedirectTargets(body, startIns, checkIns);

                il.InsertBefore(afterIns, Instruction.Create(OpCodes.Ldarg_0));
                il.InsertBefore(afterIns, Instruction.Create(OpCodes.Ldloc, arrVar));
                il.InsertBefore(afterIns, Instruction.Create(OpCodes.Stfld, tblField));
                stepCached++;
            }

            // ---- 8. v4 Cache per-frame ProcessFunc delegates in GameMain._Step & wgObjEnSt1Boss._Step ----
            int procCached = 0;
            foreach (var typeName in new[] { "GameMain", "wgObjEnSt1Boss" })
            {
                var t = game.Types.Single(x => x.Name == typeName);
                if (t.Fields.Any(f => f.Name == "portProcFunc")) continue;
                var m = t.Methods.Single(x => x.Name == "_Step");
                var body = m.Body;
                var newProc = body.Instructions.FirstOrDefault(i => i.OpCode == OpCodes.Newobj && i.Operand is MethodReference &&
                    ((MethodReference)i.Operand).DeclaringType.FullName == "wgObjSys/ProcessFunc");
                if (newProc == null || newProc.Previous == null || newProc.Previous.OpCode != OpCodes.Ldftn ||
                    newProc.Previous.Previous == null || newProc.Previous.Previous.OpCode != OpCodes.Ldarg_0) continue;
                WidenShortBranches(body);
                var procType = ((MethodReference)newProc.Operand).DeclaringType;
                var procField = new FieldDefinition("portProcFunc", FieldAttributes.Private, procType);
                t.Fields.Add(procField);
                var procVar = new VariableDefinition(procType);
                body.Variables.Add(procVar);
                var il = body.GetILProcessor();
                var ldArgIns = newProc.Previous.Previous;
                var afterIns = newProc.Next;

                var checkIns = Instruction.Create(OpCodes.Ldarg_0);
                il.InsertBefore(ldArgIns, checkIns);
                il.InsertBefore(ldArgIns, Instruction.Create(OpCodes.Ldfld, procField));
                il.InsertBefore(ldArgIns, Instruction.Create(OpCodes.Dup));
                il.InsertBefore(ldArgIns, Instruction.Create(OpCodes.Brtrue, afterIns));
                il.InsertBefore(ldArgIns, Instruction.Create(OpCodes.Pop));
                RedirectTargets(body, ldArgIns, checkIns);

                il.InsertBefore(afterIns, Instruction.Create(OpCodes.Stloc, procVar));
                il.InsertBefore(afterIns, Instruction.Create(OpCodes.Ldarg_0));
                il.InsertBefore(afterIns, Instruction.Create(OpCodes.Ldloc, procVar));
                il.InsertBefore(afterIns, Instruction.Create(OpCodes.Stfld, procField));
                il.InsertBefore(afterIns, Instruction.Create(OpCodes.Ldloc, procVar));
                procCached++;
            }

            // ---- 9. v4 D-Pad ("flechitas") + Left Stick & Zero-GC Input (Common.UpdatetInput & Pad.Update) ----
            var updInput = GameMethod("Common", "UpdatetInput");
            if (!updInput.Body.Instructions.Any(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "GetMenuHorizontal"))
            {
                foreach (var ins in updInput.Body.Instructions)
                {
                    if (ins.OpCode == OpCodes.Call && ins.Operand is MethodReference)
                    {
                        var mr = (MethodReference)ins.Operand;
                        if (mr.DeclaringType.FullName == "UnityEngine.Input" && mr.Name == "GetAxis" &&
                            ins.Previous != null && ins.Previous.OpCode == OpCodes.Ldstr)
                        {
                            var ax = (string)ins.Previous.Operand;
                            if (ax == "Horizontal")
                            {
                                ins.Previous.OpCode = OpCodes.Nop;
                                ins.Previous.Operand = null;
                                ins.Operand = LocalMethod("GetMenuHorizontal");
                            }
                            else if (ax == "Vertical")
                            {
                                ins.Previous.OpCode = OpCodes.Nop;
                                ins.Previous.Operand = null;
                                ins.Operand = LocalMethod("GetMenuVertical");
                            }
                        }
                    }
                }
            }

            var padType = game.Types.Single(t => t.Name == "Pad");
            var padUpdate = padType.Methods.Single(m => m.Name == "Update");
            if (!padUpdate.Body.Instructions.Any(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "PollPadBits"))
            {
                var commonType = game.Types.Single(t => t.Name == "Common");
                var saveDataField = commonType.Fields.Single(f => f.Name == "m_SaveData");
                var saveDataType = commonType.NestedTypes.Single(t => t.Name == "SaveData");
                var playerDataArrField = saveDataType.Fields.Single(f => f.Name == "m_PlayerData");
                var playerDataType = commonType.NestedTypes.Single(t => t.Name == "PlayerData");
                var fKeyJump = playerDataType.Fields.Single(f => f.Name == "m_KeyJump");
                var fKeyShot = playerDataType.Fields.Single(f => f.Name == "m_KeyShot");
                var fKeyBomb = playerDataType.Fields.Single(f => f.Name == "m_KeyBomb");
                var fKcShot = playerDataType.Fields.Single(f => f.Name == "m_KeyCodeShot");
                var fKcJump = playerDataType.Fields.Single(f => f.Name == "m_KeyCodeJump");
                var fKcBomb = playerDataType.Fields.Single(f => f.Name == "m_KeyCodeBomb");
                var fLev = padType.Fields.Single(f => f.Name == "m_Lev");
                var fTrg = padType.Fields.Single(f => f.Name == "m_Trg");
                var fInit = padType.Fields.Single(f => f.Name == "isInit");

                padUpdate.Body = new MethodBody(padUpdate);
                padUpdate.Body.InitLocals = true;
                var vBits = new VariableDefinition(game.TypeSystem.Int32);
                var vKeyJump = new VariableDefinition(game.TypeSystem.Int32);
                var vKeyShot = new VariableDefinition(game.TypeSystem.Int32);
                var vKeyBomb = new VariableDefinition(game.TypeSystem.Int32);
                var vKcShot = new VariableDefinition(fKcShot.FieldType);
                var vKcJump = new VariableDefinition(fKcJump.FieldType);
                var vKcBomb = new VariableDefinition(fKcBomb.FieldType);
                var vPdArr = new VariableDefinition(playerDataArrField.FieldType);
                var vPd = new VariableDefinition(playerDataType);
                padUpdate.Body.Variables.Add(vBits);
                padUpdate.Body.Variables.Add(vKeyJump);
                padUpdate.Body.Variables.Add(vKeyShot);
                padUpdate.Body.Variables.Add(vKeyBomb);
                padUpdate.Body.Variables.Add(vKcShot);
                padUpdate.Body.Variables.Add(vKcJump);
                padUpdate.Body.Variables.Add(vKcBomb);
                padUpdate.Body.Variables.Add(vPdArr);
                padUpdate.Body.Variables.Add(vPd);

                var il = padUpdate.Body.GetILProcessor();
                var callPoll = Instruction.Create(OpCodes.Ldarg_1);
                var setLev = Instruction.Create(OpCodes.Ldarg_0);

                // Defaults: keyJump=3, keyShot=0, keyBomb=1, kcShot=122(Z), kcJump=120(X), kcBomb=99(C)
                il.Emit(OpCodes.Ldc_I4_3); il.Emit(OpCodes.Stloc, vKeyJump);
                il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Stloc, vKeyShot);
                il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Stloc, vKeyBomb);
                il.Emit(OpCodes.Ldc_I4, 122); il.Emit(OpCodes.Stloc, vKcShot);
                il.Emit(OpCodes.Ldc_I4, 120); il.Emit(OpCodes.Stloc, vKcJump);
                il.Emit(OpCodes.Ldc_I4, 99);  il.Emit(OpCodes.Stloc, vKcBomb);

                // if (Conv && Common.m_SaveData != null && m_PlayerData != null && (uint)Index < len && m_PlayerData[Index] != null)
                il.Emit(OpCodes.Ldarg_2);
                il.Emit(OpCodes.Brfalse, callPoll);
                il.Emit(OpCodes.Ldsfld, saveDataField);
                il.Emit(OpCodes.Brfalse, callPoll);
                il.Emit(OpCodes.Ldsfld, saveDataField);
                il.Emit(OpCodes.Ldfld, playerDataArrField);
                il.Emit(OpCodes.Dup);
                il.Emit(OpCodes.Stloc, vPdArr);
                il.Emit(OpCodes.Brfalse, callPoll);
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Ldloc, vPdArr);
                il.Emit(OpCodes.Ldlen);
                il.Emit(OpCodes.Conv_I4);
                il.Emit(OpCodes.Bge_Un, callPoll);
                il.Emit(OpCodes.Ldloc, vPdArr);
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Ldelem_Ref);
                il.Emit(OpCodes.Dup);
                il.Emit(OpCodes.Stloc, vPd);
                il.Emit(OpCodes.Brfalse, callPoll);

                il.Emit(OpCodes.Ldloc, vPd); il.Emit(OpCodes.Ldfld, fKeyJump); il.Emit(OpCodes.Stloc, vKeyJump);
                il.Emit(OpCodes.Ldloc, vPd); il.Emit(OpCodes.Ldfld, fKeyShot); il.Emit(OpCodes.Stloc, vKeyShot);
                il.Emit(OpCodes.Ldloc, vPd); il.Emit(OpCodes.Ldfld, fKeyBomb); il.Emit(OpCodes.Stloc, vKeyBomb);
                il.Emit(OpCodes.Ldloc, vPd); il.Emit(OpCodes.Ldfld, fKcShot);  il.Emit(OpCodes.Stloc, vKcShot);
                il.Emit(OpCodes.Ldloc, vPd); il.Emit(OpCodes.Ldfld, fKcJump);  il.Emit(OpCodes.Stloc, vKcJump);
                il.Emit(OpCodes.Ldloc, vPd); il.Emit(OpCodes.Ldfld, fKcBomb);  il.Emit(OpCodes.Stloc, vKcBomb);

                // bits = LocalPlatform.PollPadBits(Index, Conv, keyJump, keyShot, keyBomb, kcShot, kcJump, kcBomb)
                il.Append(callPoll);
                il.Emit(OpCodes.Ldarg_2);
                il.Emit(OpCodes.Ldloc, vKeyJump);
                il.Emit(OpCodes.Ldloc, vKeyShot);
                il.Emit(OpCodes.Ldloc, vKeyBomb);
                il.Emit(OpCodes.Ldloc, vKcShot);
                il.Emit(OpCodes.Ldloc, vKcJump);
                il.Emit(OpCodes.Ldloc, vKcBomb);
                il.Emit(OpCodes.Call, LocalMethod("PollPadBits"));
                il.Emit(OpCodes.Stloc, vBits);

                // if (this.isInit) this.m_Trg = (bits ^ this.m_Lev) & bits;
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldfld, fInit);
                il.Emit(OpCodes.Brfalse, setLev);
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldloc, vBits);
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldfld, fLev);
                il.Emit(OpCodes.Xor);
                il.Emit(OpCodes.Ldloc, vBits);
                il.Emit(OpCodes.And);
                il.Emit(OpCodes.Stfld, fTrg);

                // this.m_Lev = bits; this.isInit = true;
                il.Append(setLev);
                il.Emit(OpCodes.Ldloc, vBits);
                il.Emit(OpCodes.Stfld, fLev);
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldc_I4_1);
                il.Emit(OpCodes.Stfld, fInit);
                il.Emit(OpCodes.Ret);
            }

            // ---- 10. FPS HUD hooks ----
            Prepend("Common", "Update", "Update");
            Prepend("Common", "OnGUI", "Draw");

            game.Write(args[2]);
            Console.WriteLine(string.Format(
                "PatchManaged v4 applied cleanly -> {0} (ach={1}, reset={2}, res={3}, stepTbl={4}, procFunc={5})",
                args[2], achFixed, resetFixed, resFixed, stepCached, procCached));
        }
    }
}
