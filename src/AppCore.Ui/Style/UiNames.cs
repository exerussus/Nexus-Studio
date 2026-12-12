using System;
using System.Collections.Generic;

namespace NexusStudio.AppCore.Ui;

/// <summary>
/// Interned names shared by style sheets and elements: classes, type names, element names, custom
/// property names and resource paths. A name becomes an int once (when a sheet is parsed or a class
/// is first used); matching and the cascade compare ints only. Id 0 means "no name".
/// </summary>
public static class UiNames
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, int> Ids = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, int>.AlternateLookup<ReadOnlySpan<char>> SpanIds = Ids.GetAlternateLookup<ReadOnlySpan<char>>();
    private static string[] names = new string[256];
    private static int count = 1;

    public const int None = 0;

    public static int Count
    {
        get
        {
            lock (Gate)
            {
                return count;
            }
        }
    }

    public static int Intern(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return None;
        }

        lock (Gate)
        {
            if (Ids.TryGetValue(name, out int id))
            {
                return id;
            }

            return Add(name);
        }
    }

    public static int Intern(ReadOnlySpan<char> name)
    {
        if (name.IsEmpty)
        {
            return None;
        }

        lock (Gate)
        {
            if (SpanIds.TryGetValue(name, out int id))
            {
                return id;
            }

            return Add(name.ToString());
        }
    }

    /// <summary>The id of an already interned name, or <see cref="None"/>; never adds.</summary>
    public static int Find(ReadOnlySpan<char> name)
    {
        if (name.IsEmpty)
        {
            return None;
        }

        lock (Gate)
        {
            return SpanIds.TryGetValue(name, out int id) ? id : None;
        }
    }

    public static string Get(int id)
    {
        lock (Gate)
        {
            return id > 0 && id < count ? names[id] : string.Empty;
        }
    }

    private static int Add(string name)
    {
        if (count == names.Length)
        {
            Array.Resize(ref names, names.Length * 2);
        }

        int id = count++;
        names[id] = name;
        Ids.Add(name, id);
        return id;
    }
}
