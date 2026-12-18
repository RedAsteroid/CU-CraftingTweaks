using System;
using System.Reflection;
using UnityEngine;

namespace CraftingTweaks;

/// <summary>
/// Optional bridge to the multiplayer mod. Nothing here is a compile-time
/// dependency: the assembly is discovered at runtime and every failure falls
/// back to the single-player path.
/// </summary>
internal static class MultiplayerCompat
{
    private const string TogetherAssembly = "CasualtiesMP";
    private const string TogetherStateType = "Together.Net";
    private const string TogetherStateMember = "IsRunning";
    private const string TogetherItemSyncType = "Together.ItemSync";
    private const string TogetherCraftCommitType = "Together.CraftCommit";
    private const string TogetherClientMainType = "Together.ClientMain";
    private const string TogetherDisplayName = "Together";

    private const string LegacyAssembly = "KrokoshaCasualtiesMP";
    private const string LegacyStateType = "KrokoshaCasualtiesMP.KrokoshaScavMultiplayer";
    private const string LegacyStateMember = "network_system_is_running";
    private const string LegacyItemSyncType = "KrokoshaCasualtiesMP.ItemSync";
    private const string LegacyDisplayName = "Krokosha Casualties MP";

    private const float BindRetrySeconds = 2f;
    private const float SessionProbeSeconds = 0.5f;
    private const float ReachMaxDistance = 20f;
    private const float DefaultCraftWaitSeconds = 15f;
    private const float MaxCraftWaitSeconds = 60f;

    private static bool bound;
    private static bool bindFailureLogged;
    private static float nextBindAttemptAt = -999f;

    private static string backendName;
    private static string backendAssembly;
    private static Func<bool> sessionProbe;
    private static Func<Item, Body, float, bool, bool> reachCheck;
    private static int reachFailures;

    private static MethodInfo requestCraftMethod;
    private static FieldInfo requestPendingField;
    private static FieldInfo requestAcceptedField;
    private static FieldInfo requestReasonField;
    private static FieldInfo requestOutstandingField;
    private static FieldInfo clientPingField;

    private static float nextSessionProbeAt = -999f;
    private static bool sessionActive;

    internal static string BackendName => backendName;
    internal static string BackendAssembly => backendAssembly;

    internal static bool IsSessionActive
    {
        get
        {
            EnsureBound();
            if (sessionProbe == null)
            {
                return false;
            }

            float now = Time.unscaledTime;
            if (now < nextSessionProbeAt)
            {
                return sessionActive;
            }

            nextSessionProbeAt = now + SessionProbeSeconds;
            try
            {
                sessionActive = sessionProbe();
            }
            catch (Exception exception)
            {
                sessionActive = false;
                CraftingTweaksPlugin.Log?.LogDebug(
                    $"[Multiplayer] {backendName} session probe failed: {exception.Message}");
            }

            return sessionActive;
        }
    }

    internal static bool IsReachAllowed(Item item, Body body)
    {
        EnsureBound();
        if (item == null || body == null || reachCheck == null || !IsSessionActive)
        {
            return true;
        }

        try
        {
            bool reached = reachCheck(item, body, ReachMaxDistance, false);
            reachFailures = 0;
            return reached;
        }
        catch (Exception exception)
        {
            reachFailures++;
            if (reachFailures >= 3)
            {
                reachCheck = null;
            }

            CraftingTweaksPlugin.Log?.LogWarning(
                $"[Multiplayer] {backendName} reach check failed: {exception.Message}");
            return true;
        }
    }

    internal static bool CanUseCraftRequest
    {
        get
        {
            EnsureBound();
            return requestCraftMethod != null &&
                   requestPendingField != null &&
                   requestAcceptedField != null &&
                   IsSessionActive;
        }
    }

    /// <summary>
    /// True while Together's CraftCommit.Request has an open attempt. The
    /// attempt is cleared by polling Request again, not by merely reading this
    /// field. Fails open when Together does not expose the field.
    /// </summary>
    internal static bool IsRequestOutstanding
    {
        get
        {
            EnsureBound();
            if (requestOutstandingField == null)
            {
                return false;
            }

            try
            {
                return requestOutstandingField.GetValue(null) is bool outstanding && outstanding;
            }
            catch (Exception exception)
            {
                requestOutstandingField = null;
                CraftingTweaksPlugin.Log?.LogDebug(
                    $"[Multiplayer] {backendName} outstanding-request probe failed: {exception.Message}");
                return false;
            }
        }
    }

    /// <summary>
    /// Matches QOL Unknown's multiplayer craft wait window: a 15 second base
    /// plus a small ping allowance, capped at 60 seconds so an invalid or
    /// extreme local ping value cannot block crafting indefinitely.
    /// </summary>
    internal static float GetCraftWaitSeconds()
    {
        EnsureBound();
        float pingMs = 0f;
        if (clientPingField != null)
        {
            try
            {
                if (clientPingField.GetValue(null) is int ping && ping > 0)
                {
                    pingMs = ping;
                }
            }
            catch (Exception exception)
            {
                clientPingField = null;
                CraftingTweaksPlugin.Log?.LogDebug(
                    $"[Multiplayer] {backendName} ping probe failed: {exception.Message}");
            }
        }

        return Mathf.Min(MaxCraftWaitSeconds, DefaultCraftWaitSeconds + pingMs * 0.008f);
    }

    /// <summary>
    /// Calls Together's CraftCommit.Request. The first call starts a craft;
    /// subsequent calls poll the same step until Pending becomes false.
    /// Returns false when the backend or API is unavailable.
    /// </summary>
    internal static bool TryRequestCraft(PlayerCamera camera, Recipe recipe,
        out bool pending, out bool accepted, out string reason)
    {
        pending = false;
        accepted = false;
        reason = string.Empty;

        if (camera == null || recipe == null || !CanUseCraftRequest)
        {
            return false;
        }

        try
        {
            object step = requestCraftMethod.Invoke(null, new object[] { camera, recipe });
            if (step == null)
            {
                reason = "null CraftStep";
                return false;
            }

            pending = (bool)requestPendingField.GetValue(step);
            accepted = (bool)requestAcceptedField.GetValue(step);
            reason = requestReasonField?.GetValue(step)?.ToString() ?? string.Empty;
            return true;
        }
        catch (Exception exception)
        {
            CraftingTweaksPlugin.Log?.LogWarning(
                $"[Multiplayer] {backendName} craft request failed: {exception.Message}");
            return false;
        }
    }

    private static void EnsureBound()
    {
        if (bound)
        {
            return;
        }

        float now = Time.unscaledTime;
        if (now < nextBindAttemptAt)
        {
            return;
        }

        nextBindAttemptAt = now + BindRetrySeconds;

        if (TryBind(TogetherAssembly, TogetherStateType, TogetherStateMember,
                TogetherItemSyncType, TogetherCraftCommitType, TogetherDisplayName))
        {
            return;
        }

        if (TryBind(LegacyAssembly, LegacyStateType, LegacyStateMember,
                LegacyItemSyncType, null, LegacyDisplayName))
        {
            return;
        }

        if (!bindFailureLogged)
        {
            bindFailureLogged = true;
            CraftingTweaksPlugin.Log?.LogDebug(
                "[Multiplayer] No multiplayer backend loaded; using single-player rules.");
        }
    }

    private static bool TryBind(string assemblyName, string stateTypeName, string stateMemberName,
        string itemSyncTypeName, string craftCommitTypeName, string displayName)
    {
        Assembly assembly = FindLoadedAssembly(assemblyName);
        if (assembly == null)
        {
            return false;
        }

        try
        {
            Type stateType = assembly.GetType(stateTypeName, throwOnError: false);
            Func<bool> probe = stateType == null ? null : BindStateProbe(stateType, stateMemberName);
            if (probe == null)
            {
                return false;
            }

            Type itemSyncType = assembly.GetType(itemSyncTypeName, throwOnError: false);
            Func<Item, Body, float, bool, bool> reach = itemSyncType == null
                ? null
                : BindReachCheck(itemSyncType);

            MethodInfo craftRequest = null;
            FieldInfo pendingField = null;
            FieldInfo acceptedField = null;
            FieldInfo reasonField = null;
            FieldInfo outstandingField = null;
            if (!string.IsNullOrEmpty(craftCommitTypeName))
            {
                Type craftCommitType = assembly.GetType(craftCommitTypeName, throwOnError: false);
                BindCraftRequest(craftCommitType, out craftRequest, out pendingField,
                    out acceptedField, out reasonField);
                outstandingField = craftCommitType?.GetField("_stepOpen",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (outstandingField != null && outstandingField.FieldType != typeof(bool))
                {
                    outstandingField = null;
                }
            }

            FieldInfo pingField = null;
            if (string.Equals(assemblyName, TogetherAssembly, StringComparison.Ordinal))
            {
                Type clientMainType = assembly.GetType(TogetherClientMainType, throwOnError: false);
                pingField = clientMainType?.GetField("LOCAL_PING",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (pingField != null && pingField.FieldType != typeof(int))
                {
                    pingField = null;
                }
            }

            backendName = displayName;
            backendAssembly = assemblyName;
            sessionProbe = probe;
            reachCheck = reach;
            requestCraftMethod = craftRequest;
            requestPendingField = pendingField;
            requestAcceptedField = acceptedField;
            requestReasonField = reasonField;
            requestOutstandingField = outstandingField;
            clientPingField = pingField;
            reachFailures = 0;
            nextSessionProbeAt = -999f;
            bound = true;

            CraftingTweaksPlugin.Log?.LogInfo(
                $"[Multiplayer] Using {displayName} ({assemblyName} {assembly.GetName().Version}); " +
                $"reach-aware={reach != null}, craft-request={craftRequest != null}, " +
                $"request-state={outstandingField != null}, ping={pingField != null}.");
            return true;
        }
        catch (Exception exception)
        {
            CraftingTweaksPlugin.Log?.LogWarning(
                $"[Multiplayer] Could not bind {displayName}: {exception.Message}");
            return false;
        }
    }

    private static void BindCraftRequest(Type craftCommitType, out MethodInfo method,
        out FieldInfo pendingField, out FieldInfo acceptedField, out FieldInfo reasonField)
    {
        method = null;
        pendingField = null;
        acceptedField = null;
        reasonField = null;

        if (craftCommitType == null)
        {
            return;
        }

        method = craftCommitType.GetMethod("Request",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
            binder: null,
            types: new[] { typeof(PlayerCamera), typeof(Recipe) },
            modifiers: null);
        if (method == null || !method.IsStatic || method.ReturnType == null)
        {
            method = null;
            return;
        }

        Type stepType = method.ReturnType;
        pendingField = stepType.GetField("Pending",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        acceptedField = stepType.GetField("Accepted",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        reasonField = stepType.GetField("Reason",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

        if (pendingField == null || pendingField.FieldType != typeof(bool) ||
            acceptedField == null || acceptedField.FieldType != typeof(bool))
        {
            method = null;
            pendingField = null;
            acceptedField = null;
            reasonField = null;
        }
    }

    private static Assembly FindLoadedAssembly(string name)
    {
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            try
            {
                if (string.Equals(assembly.GetName().Name, name, StringComparison.Ordinal))
                {
                    return assembly;
                }
            }
            catch (Exception)
            {
                // Dynamic assemblies without a name are not candidates.
            }
        }

        return null;
    }

    private static Func<bool> BindStateProbe(Type stateType, string memberName)
    {
        PropertyInfo property = stateType.GetProperty(memberName,
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        if (property != null && property.PropertyType == typeof(bool))
        {
            MethodInfo getter = property.GetGetMethod(nonPublic: true);
            if (getter != null && getter.IsStatic && getter.GetParameters().Length == 0)
            {
                return (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), getter);
            }
        }

        FieldInfo field = stateType.GetField(memberName,
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        if (field != null && field.FieldType == typeof(bool))
        {
            return () => (bool)field.GetValue(null);
        }

        return null;
    }

    private static Func<Item, Body, float, bool, bool> BindReachCheck(Type itemSyncType)
    {
        MethodInfo method = itemSyncType.GetMethod("CheckIfBodyReachThisItem",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
            binder: null,
            types: new[] { typeof(Item), typeof(Body), typeof(float), typeof(bool) },
            modifiers: null);
        if (method == null || method.ReturnType != typeof(bool))
        {
            return null;
        }

        return (Func<Item, Body, float, bool, bool>)Delegate.CreateDelegate(
            typeof(Func<Item, Body, float, bool, bool>), method);
    }
}
