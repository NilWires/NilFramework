using System;
using System.Collections.Generic;
using System.Text.Json;
using NilFramework.Tests.Collections;

int[] seeds = [0, 1, -1, 17, 255, 32767];
string[] names = { "List", "Queue", "Stack", "Values", "Enumerators", "Errors", "ConstrainedDispose", "Interfaces", "Ranges", "Equality", "Search", "Dictionary", "DictionaryValues", "DictionaryViews", "Sets", "SetInterfaces", "NullSets", "NonGeneric", "Initializers", "EqualityEdges", "HashVersions" };
var valuesByCase = new int[names.Length][];
for (int test = 0; test < names.Length; test++)
{
    string name = names[test];
    var call = typeof(Cases).GetMethod(name)!.CreateDelegate<Func<int, int>>();
    var values = new int[seeds.Length];
    for (int i = 0; i < seeds.Length; i++) values[i] = call(seeds[i]);
    valuesByCase[test] = values;
}
Console.WriteLine(JsonSerializer.Serialize(new { seeds, names, valuesByCase }));
