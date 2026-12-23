using System;
using System.Collections.Generic;
using System.Linq;
using Mosaic.Project;
using Mosaic.Runs;

namespace Mosaic.Ui
{
    /// <summary>A treatment of the project: its run, its name in the run, and the items of the files its simulation reads.</summary>
    public sealed record Treatment(string Run, string Name, string Management, string Site, string Envirotyping)
    {
        public string Label => Run == Name ? Name : $"{Run} · {Name}";
    }

    /// <summary>
    /// Where a treatment's simulation is set, as APSIM's Clock node, DSSAT's simulation controls and PCSE's crop calendar
    /// set theirs — but in the files that already hold it: its clock (the start, the end) in the management, its crop
    /// calendar in the management (the sowing date, fixed or estimated), the site (the sowing window) and the
    /// envirotyping (the resources made unlimited), its management in the management (the fertilisation, the
    /// irrigation and the applications). The fields and the tables as those files' own forms lay them out.
    /// </summary>
    public static class SimulationSettings
    {
        /// <summary>One block of settings: what it is part of, its name, the file it is written in, its fields.</summary>
        public sealed record Block(string Part, string File, FormSpec Fields, Func<Treatment, string> ItemOf);

        public const string Clock = "Clock", CropCalendar = "Crop calendar", Management = "Management";

        public static readonly IReadOnlyList<Block> Blocks = new[]
        {
            new Block(Clock, "Management", new FormSpec(FileContainer.ManagementID, "Clock", "",
                Take(FormSpecs.Management, "Simulation start", "Start"),
                Take(FormSpecs.Management, "Simulation end", "End")), t => t.Management),
            new Block(CropCalendar, "Management", new FormSpec(FileContainer.ManagementID, "Sowing", "",
                Take(FormSpecs.Management, "Sowing", "Sowing", "SowingDate"),
                Take(FormSpecs.Management, "Sowing date estimation", "Sowing date estimated")), t => t.Management),
            new Block(CropCalendar, "Site and weather", new FormSpec(FileContainer.SiteID, "Sowing window", "",
                Take(FormSpecs.Site, "Sowing window", "Sowing window")), t => t.Site),
            new Block(CropCalendar, "Envirotyping", new FormSpec(FileContainer.EnvirotypingID, "Unlimited resources", "",
                Take(FormSpecs.Envirotyping, "Unlimited resources", "Unlimited resources")), t => t.Envirotyping),
            new Block(Management, "Management", new FormSpec(FileContainer.ManagementID, "Fertilisation", "",
                Take(FormSpecs.Management, "Nitrogen fertilisation rules", "Fertilisation rules")), t => t.Management),
            new Block(Management, "Management", new FormSpec(FileContainer.ManagementID, "Irrigation", "",
                Take(FormSpecs.Management, "Automatic irrigation at sowing", "Automatic irrigation at sowing"),
                Take(FormSpecs.Management, "Automatic irrigation after emergence", "Automatic irrigation after emergence")),
                t => t.Management),
            // one table in the file, nitrogen and water on the same row: one table here too
            new Block(Management, "Management", new FormSpec(FileContainer.ManagementID, "Applications", "",
                Table(FormSpecs.Management, "Dated applications"),
                Table(FormSpecs.Management, "Applications by stage"),
                Take(FormSpecs.Management, "Totals", "Totals")), t => t.Management),
        };

        /// <summary>The project's treatments: each run's, or the run itself when it has none; with the items they name.</summary>
        public static List<Treatment> Treatments()
        {
            var list = new List<Treatment>();
            List<RunItem> runs;
            try { runs = ProjectFile.This?.FileContainer?.RunFile?.Items?.ToList() ?? new List<RunItem>(); }
            catch (Exception) { return list; }
            foreach (var run in runs)
            {
                var multi = run.Multi?.MultiRuns;
                if (multi == null) continue;
                for (int i = 0; i < multi.Count; i++)
                {
                    var t = multi[i];
                    var name = string.IsNullOrWhiteSpace(t.RunIDAgMip) ? $"#{i + 1}  {t.ManagementItem}" : t.RunIDAgMip;
                    list.Add(new Treatment(run.Name, name, t.ManagementItem, t.SiteItem, t.EnvirotypingItem));
                }
            }
            return list;
        }

        /// <summary>A table of a file's form, as it is: its columns, its rows' making and sorting, when it shows.</summary>
        private static TableSpec Table(FormSpec spec, string title) =>
            spec.Sections.OfType<TableSpec>().First(t => t.Title == title);

        /// <summary>A group of a file's form, under another title, with only some of its fields when they are named.</summary>
        private static GroupSpec Take(FormSpec spec, string group, string title, params string[] only)
        {
            var source = spec.Sections.OfType<GroupSpec>().First(g => g.Title == group);
            var fields = only.Length == 0 ? source.Fields : source.Fields.Where(f => only.Contains(f.Property)).ToArray();
            return new GroupSpec(title, fields) { When = source.When, Note = source.Note };
        }
    }
}
