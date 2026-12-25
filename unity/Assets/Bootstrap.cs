using System;
using System.Reflection;
using UnityEngine;

/// <summary>Loads the test and the mod's code from a DLL while running, as BepInEx does with a mod: test.x86_64 -test DLL ...</summary>
public sealed class Bootstrap : MonoBehaviour
{
    private void Start()
    {
        var a = Environment.GetCommandLineArgs();
        gameObject.AddComponent(Assembly.LoadFrom(a[Array.IndexOf(a, "-test") + 1]).GetType("WorldTest", true));
    }
}
