using System;
using System.Collections;
using System.Collections.Generic;
using Iot.Device.Bmxx80;
using UnitsNet;

namespace NilFramework.Compatibility.Collections;

public static class Cases
{
    public static int Profile(int seed)
    {
        var first = new Bme680HeaterProfileConfig(Bme680HeaterProfile.Profile1, 120, Duration.FromMilliseconds(100 + seed));
        var second = new Bme680HeaterProfileConfig(Bme680HeaterProfile.Profile2, 180, Duration.FromMilliseconds(200 + seed));
        var profiles = new ListBme680HeaterProfileConfig(2); profiles.Add(first); profiles.Add(second);
        profiles.Insert(1, first); profiles.RemoveAt(0);
        int hash = profiles.Count;
        foreach (Bme680HeaterProfileConfig profile in profiles)
            hash = unchecked(hash * 31 + profile.HeaterResistance + (int)profile.HeaterDuration.Milliseconds);
        hash = unchecked(hash * 31 + profiles.IndexOf(second));
        hash = unchecked(hash * 31 + (profiles.Contains(first) ? 1 : 0));
        var copy = new Bme680HeaterProfileConfig[2]; profiles.CopyTo(copy);
        hash = unchecked(hash * 31 + (copy[0] == first && copy[1] == second ? 1 : 0));
        var snapshot = profiles.ToArray();
        var duplicate = new ListBme680HeaterProfileConfig((IEnumerable)profiles);
        duplicate.AddRange(profiles); hash = unchecked(hash * 31 + duplicate.Count);
        profiles.Remove(second); hash = unchecked(hash * 31 + profiles.Count);
        return unchecked(hash * 31 + (snapshot[1] == second ? 1 : 0));
    }

    // This probe records upstream behavior, including its range-loop defect.
    // It must not be presented as List<T>-compatible range semantics.
    public static int UpstreamRanges(int seed)
    {
        var profiles = new ListBme680HeaterProfileConfig();
        for (int i = 0; i < 4; i++) profiles.Add(new Bme680HeaterProfileConfig(Bme680HeaterProfile.Profile1, (ushort)(seed & 255), Duration.FromMilliseconds(i)));
        var range = profiles.GetRange(1, 2);
        var copy = new Bme680HeaterProfileConfig[4]; profiles.CopyTo(1, copy, 0, 2);
        return range.Count * 100 + (copy[0] == null ? 10 : 0) + (copy[1] != null ? 1 : 0);
    }
}
