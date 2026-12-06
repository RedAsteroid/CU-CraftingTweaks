using System;
using System.Collections;
using UnityEngine;

namespace CraftingTweaks;

/// <summary>
/// Local replacement for the former shared runtime host. It keeps the update
/// callback and coroutines on a hidden, scene-persistent GameObject so the mod
/// can keep working even if the BepInEx plugin component is destroyed.
/// </summary>
internal sealed class CraftingTweaksRuntimeHost : MonoBehaviour
{
    internal Action UpdateCallback;

    private void Update()
    {
        UpdateCallback?.Invoke();
    }
}

internal static class CraftingTweaksRuntime
{
    private const string HostName = "CraftingTweaksRuntime";
    private static CraftingTweaksRuntimeHost host;

    internal static void Initialize(Action updateCallback)
    {
        if (host == null)
        {
            GameObject hostObject = GameObject.Find(HostName);
            if (hostObject == null)
            {
                hostObject = new GameObject(HostName);
                UnityEngine.Object.DontDestroyOnLoad(hostObject);
                hostObject.hideFlags = HideFlags.HideAndDontSave;
            }

            host = hostObject.GetComponent<CraftingTweaksRuntimeHost>() ??
                   hostObject.AddComponent<CraftingTweaksRuntimeHost>();
        }

        host.UpdateCallback = updateCallback;
    }

    internal static Coroutine StartCoroutine(IEnumerator routine)
    {
        if (host == null || routine == null)
        {
            return null;
        }

        return host.StartCoroutine(routine);
    }

    internal static void StopCoroutine(Coroutine coroutine)
    {
        if (host != null && coroutine != null)
        {
            host.StopCoroutine(coroutine);
        }
    }

    internal static void Shutdown()
    {
        if (host == null)
        {
            return;
        }

        host.StopAllCoroutines();
        UnityEngine.Object.Destroy(host.gameObject);
        host = null;
    }
}
