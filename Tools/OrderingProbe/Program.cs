using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using ShellEd;

int failures = 0;
void Check(string name, string[] initial, string source, int destination, string[] visible, string[] expected)
{
    var entries = new ObservableCollection<string>(initial);
    var events = new List<string>();
    entries.CollectionChanged += (_, e) => events.Add(e.Action.ToString());
    bool moved = MenuEntryOrdering.MoveVisible(entries, source, destination, visible);
    bool passed = entries.SequenceEqual(expected) && events.All(action => action == "Move");
    Console.WriteLine($"{(passed ? "PASS" : "FAIL")} {name}: {string.Join(", ", entries)}");
    if (!passed) failures++;
}

Check("Move down", new[] {"A","B","C"}, "A", 2, new[] {"A","B","C"}, new[] {"B","C","A"});
Check("Move up", new[] {"A","B","C"}, "C", 0, new[] {"A","B","C"}, new[] {"C","A","B"});
Check("Hidden slot", new[] {"A","H","B","C"}, "C", 0, new[] {"A","B","C"}, new[] {"C","H","A","B"});
Check("Invalid index", new[] {"A","B"}, "A", 3, new[] {"A","B"}, new[] {"A","B"});
Check("Same position", new[] {"A","B"}, "B", 1, new[] {"A","B"}, new[] {"A","B"});
void CheckOrder(string name, bool passed)
{
    Console.WriteLine($"{(passed ? "PASS" : "FAIL")} {name}");
    if (!passed) failures++;
}

var keys = new[] { "Open", "A", "B", "C", "Other" };
string saved = StaticVerbOrdering.MergeOrder(keys, "Open,A,B,C,Other", new[] { "C", "A", "B" });
CheckOrder("Reload saved order", StaticVerbOrdering.OrderNames(keys, saved)
    .SequenceEqual(new[] { "Open", "C", "A", "B", "Other" }));
CheckOrder("Preserve default verb", StaticVerbOrdering.MergeOrder(keys, "Open,A,B,C,Other",
    new[] { "C", "A", "Open", "B" }).StartsWith("Open,"));
CheckOrder("Preserve unrelated verb", saved.Split(',').Last() == "Other");
CheckOrder("Preserve implicit default", StaticVerbOrdering.MergeOrder(keys, null,
    new[] { "C", "B", "A" }).StartsWith("Open,"));
CheckOrder("Preserve missing default action", StaticVerbOrdering.MergeOrder(keys, "none",
    new[] { "C", "B", "A" }) == "none,C,B,A,Open,Other");
CheckOrder("Reload order without default action", StaticVerbOrdering.OrderNames(keys, "none,C,B,A,Open,Other")
    .SequenceEqual(new[] { "C", "B", "A", "Open", "Other" }));
CheckOrder("Move first without default action", StaticVerbOrdering.MergeOrder(new[] { "A", "B", "C" }, null,
    new[] { "C", "A", "B" }, false) == "C,A,B");
return failures == 0 ? 0 : 1;
