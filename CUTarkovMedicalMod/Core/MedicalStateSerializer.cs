using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace CUTarkovMedicalMod.Core;

/// <summary>
/// 效果控制器状态的**自描述**序列化：反射控制器自身类型（及其自定义基类）声明的
/// 实例字段，不依赖任何外部字段名白名单。字段改名只会改变新存档的键名，
/// 不会再出现「漏登记 → 静默丢效果」。旧格式存档按用户约定直接忽略。
/// </summary>
public static class MedicalStateSerializer
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public |
                                       BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    public static JObject Capture(MonoBehaviour controller, Body? body = null)
    {
        var state = new JObject();
        for (var t = controller.GetType(); t != null && t != typeof(MonoBehaviour) &&
                                           t != typeof(Component) && t != typeof(UnityEngine.Object);
             t = t.BaseType)
        {
            foreach (var f in t.GetFields(Flags))
            {
                if (f.IsStatic || f.IsNotSerialized) continue;
                if (ShouldSkip(f.FieldType)) continue;
                try
                {
                    var value = f.GetValue(controller);
                    if (value == null) continue;
                    state[f.Name] = Write(value, f.FieldType, body);
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning($"[MedicalState] capture field '{t.Name}.{f.Name}' failed: {ex.Message}");
                }
            }
        }
        return state;
    }

    public static void Restore(MonoBehaviour controller, JObject state, Body? body = null)
    {
        if (state == null) return;
        for (var t = controller.GetType(); t != null && t != typeof(MonoBehaviour) &&
                                           t != typeof(Component) && t != typeof(UnityEngine.Object);
             t = t.BaseType)
        {
            foreach (var f in t.GetFields(Flags))
            {
                if (f.IsStatic || f.IsNotSerialized || ShouldSkip(f.FieldType)) continue;
                var token = state[f.Name];
                if (token == null || token.Type == JTokenType.Null) continue;
                try
                {
                    var value = Read(token, f.FieldType, body);
                    if (value != null) f.SetValue(controller, value);
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning($"[MedicalState] restore field '{t.Name}.{f.Name}' failed: {ex.Message}");
                }
            }
        }
    }

    private static bool ShouldSkip(Type t)
    {
        if (typeof(UnityEngine.Object).IsAssignableFrom(t)) return true;
        if (typeof(Delegate).IsAssignableFrom(t)) return true;
        if (t.IsPointer || t.IsByRef || t.ContainsGenericParameters) return true;
        if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(Dictionary<,>) &&
            !IsSupportedDictionary(t)) return true;
        return false;
    }

    private static bool IsSupportedDictionary(Type t)
    {
        var args = t.GetGenericArguments();
        return args.Length == 2 && (args[1] == typeof(float) || args[1] == typeof(int) ||
                                    args[1] == typeof(bool)) && IsScalarKey(args[0]);
    }

    private static bool IsScalarKey(Type t) => t == typeof(int) || t == typeof(string) ||
                                               typeof(UnityEngine.Object).IsAssignableFrom(t);

    private static JToken Write(object value, Type declared, Body? body)
    {
        var t = value.GetType();
        if (IsScalar(t)) return new JValue(value);
        if (t.IsEnum) return new JValue(Convert.ToInt32(value));
        if (value is Vector2 v2) return new JObject { ["x"] = v2.x, ["y"] = v2.y };
        if (value is Vector3 v3) return new JObject { ["x"] = v3.x, ["y"] = v3.y, ["z"] = v3.z };
        if (value is Color c) return new JObject { ["r"] = c.r, ["g"] = c.g, ["b"] = c.b, ["a"] = c.a };
        if (value is Array arr)
        {
            var a = new JArray();
            foreach (var item in arr) a.Add(item == null ? JValue.CreateNull() : Write(item, item.GetType(), body));
            return a;
        }
        if (value is IDictionary dict && IsSupportedDictionary(t))
        {
            var o = new JObject();
            foreach (DictionaryEntry e in dict)
            {
                var key = KeyOf(e.Key, body);
                if (key == null) continue;
                o[key] = e.Value == null ? JValue.CreateNull() : Write(e.Value, e.Value.GetType(), body);
            }
            return o;
        }
        try { return JToken.FromObject(value); }
        catch { return new JObject { ["__unsupported"] = t.FullName }; }
    }

    private static object? Read(JToken token, Type declared, Body? body)
    {
        var t = Nullable.GetUnderlyingType(declared) ?? declared;
        if (t == typeof(float)) return token.Value<float>();
        if (t == typeof(double)) return token.Value<double>();
        if (t == typeof(int)) return token.Value<int>();
        if (t == typeof(long)) return token.Value<long>();
        if (t == typeof(bool)) return token.Value<bool>();
        if (t == typeof(string)) return token.Value<string>();
        if (t.IsEnum) return Enum.ToObject(t, token.Value<int>());
        if (t == typeof(Vector2) && token is JObject o2)
            return new Vector2(o2.Value<float>("x"), o2.Value<float>("y"));
        if (t == typeof(Vector3) && token is JObject o3)
            return new Vector3(o3.Value<float>("x"), o3.Value<float>("y"), o3.Value<float>("z"));
        if (t == typeof(Color) && token is JObject oc)
            return new Color(oc.Value<float>("r"), oc.Value<float>("g"), oc.Value<float>("b"), oc.Value<float>("a"));
        if (t.IsArray && token is JArray ja)
        {
            var et = t.GetElementType()!;
            var arr = Array.CreateInstance(et, ja.Count);
            for (var i = 0; i < ja.Count; i++)
            {
                var v = Read(ja[i], et, body);
                if (v != null) arr.SetValue(v, i);
            }
            return arr;
        }
        if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(Dictionary<,>) &&
            IsSupportedDictionary(t) && token is JObject jo)
        {
            var args = t.GetGenericArguments();
            var dict = (IDictionary)Activator.CreateInstance(t)!;
            foreach (var p in jo.Properties())
            {
                var k = KeyFrom(p.Name, args[0], body);
                if (k == null) continue;
                var v = Read(p.Value, args[1], body);
                if (v != null) dict[k] = v;
            }
            return dict;
        }
        return token.ToObject(t);
    }

    private static bool IsScalar(Type t) =>
        t.IsPrimitive || t == typeof(string) || t == typeof(decimal);

    private static string? KeyOf(object key, Body? body)
    {
        if (key == null) return null;
        if (key is string s) return s;
        if (key is int i) return i.ToString();
        if (key is Limb limb && body?.limbs != null)
        {
            var idx = Array.IndexOf(body.limbs, limb);
            return idx >= 0 ? "limb:" + idx : null;
        }
        return key.ToString();
    }

    private static object? KeyFrom(string key, Type keyType, Body? body)
    {
        if (keyType == typeof(string)) return key;
        if (keyType == typeof(int)) return int.TryParse(key, out var i) ? (object)i : null;
        if (typeof(Limb).IsAssignableFrom(keyType) && key.StartsWith("limb:", StringComparison.Ordinal) &&
            int.TryParse(key.Substring(5), out var idx) && body?.limbs != null &&
            idx >= 0 && idx < body.limbs.Length)
            return body.limbs[idx];
        return null;
    }
}
