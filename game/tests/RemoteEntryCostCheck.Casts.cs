using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Godot;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

public partial class RemoteEntryCostCheck
{
    /// <summary>
    /// The main thread's time and bytes of the body clip of a player's first cast (RemoteLayer.SkillAnim): for the skills
    /// listed at its entry (read and sampled on the workers by then) and for as many skills nothing listed, which the cast
    /// reads itself.
    /// </summary>
    async System.Threading.Tasks.Task FirstCasts()
    {
        var skills = Ms2.Formats.World.SkillTable.For(packs);
        var jobs = Ms2.Ui.Skills.JobTable.Load(packs);
        List<(int Id, int Level)> Tab(int job) => jobs.GetJobData(job) is { } d
            ? d.Skills.Where(s => s.JobLevel <= 1).Select(s => ((int)s.SkillId, 1)).Take(RemoteLayer.RemoteSkillsPerPlayer).ToList() : new();
        var group = Group(1);
        var u = group[0].User;
        var listed = Tab(20);
        foreach (var (id, level) in listed) u.Skills.Add((id, level, false, true));
        await Pass("caster", group, () => group.ForEach(Send), false, true);
        for (int i = 0; i < 120; i++) await Frame();
        byte gender = u.User.Gender;
        void Time(string what, List<string> seqs)
        {
            double sum = 0, worst = 0;
            int made = 0;
            long bytes = 0;
            foreach (var seq in seqs)
            {
                long at = Stopwatch.GetTimestamp(), b = System.GC.GetAllocatedBytesForCurrentThread();
                bool any = layer.SkillAnim(gender, seq).an != null;
                double ms = Stopwatch.GetElapsedTime(at).TotalMilliseconds;
                if (!any) continue;
                bytes += System.GC.GetAllocatedBytesForCurrentThread() - b;
                sum += ms; made++;
                if (ms > worst) worst = ms;
            }
            GD.Print(string.Create(CultureInfo.InvariantCulture,
                $"entry cost [first casts, {what}] {made} clips, {sum / System.Math.Max(1, made):0.00} ms each, worst {worst:0.00} ms, {bytes / 1024 / System.Math.Max(1, made)} KB each"));
        }
        var ready = CastPrefetch.Sequences(skills, listed);
        var others = CastPrefetch.Sequences(skills, Tab(30).Concat(Tab(40)).ToList()).Except(ready).ToList();
        Time("not listed", others);
        Time("listed", ready);
        await Leave(group, false, "caster gone");
    }
}
