using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Xml.Linq;

using Mosaic.Orchestration;
using Mosaic.Project;
using Mosaic.Registry;
using Mosaic.Simulation;

namespace Mosaic.Outputs
{
    /// <summary>
    /// The run resolved: one file a treatment,
    /// <c>Resolved/&lt;treatment&gt;.xml</c> beside the tables, that says everything its results depend on.
    /// <list type="bullet">
    /// <item>the platform, and the lists of its registry the run read, with their contract and their fingerprint;</item>
    /// <item>the model — the project's .model.xml, the models it starts from —, its version, the one the project pins;</item>
    /// <item>every package it called, with its version, the fingerprint of its branchement and of the code that ran;</item>
    /// <item>the project's files, each with its fingerprint;</item>
    /// <item>each option's value and where it comes from;</item>
    /// <item>each parameter of each component as its package was given it, and where it comes from.</item>
    /// </list>
    ///
    /// <para><b>A fingerprint</b> is the start of the SHA-256 of the file's bytes: two runs whose fingerprints all agree ran
    /// the same thing. A version is what a modeller says; a fingerprint is what was there.</para>
    ///
    /// <para>The parameters are noted as the components are built (<see cref="Parameter"/>), before the first step; the
    /// file is written with the treatment's other files, once its folder and name are known.</para>
    /// </summary>
    public static class ResolvedRun
    {
        public const string Folder = "Resolved", Contract = "resolved 1";

        // what the components were given, in the order they were built: (component, parameter) -> (value, origin)
        private static readonly Dictionary<(string, string), (object Value, string Origin)> _parameters = new();
        private static readonly List<(string, string)> _order = new();
        // the packages called: name -> (version, the assembly that ran)
        private static readonly Dictionary<string, (string Version, string Assembly)> _packages = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>A treatment starts: what the previous one was given is forgotten.</summary>
        public static void Begin()
        {
            lock (_parameters)
            {
                _parameters.Clear();
                _order.Clear();
                _packages.Clear();
            }
        }

        /// <summary>A component built: its package, and the code that runs it.</summary>
        public static void Called(ComponentDeclaration component, string assembly)
        {
            // a step of the simulation is no package: its code is the platform's
            var package = component.Package;
            if (string.IsNullOrWhiteSpace(package)) return;
            lock (_parameters)
                if (!_packages.ContainsKey(package)) _packages[package] = (component.PackageVersion, assembly);
        }

        /// <summary>A parameter given to a component's package: its value, and where it comes from.</summary>
        public static void Parameter(string component, string name, object value, string origin)
        {
            var key = (component ?? "", name ?? "");
            lock (_parameters)
            {
                if (!_parameters.ContainsKey(key)) _order.Add(key);
                _parameters[key] = (value, origin);
            }
        }

        /// <summary>
        /// Where the treatment about to run writes its files, and its name: set by the run mode before the run, so that the
        /// file can be written before the first step (<see cref="WriteBeforeSteps"/>); null when no mode said it.
        /// </summary>
        public static (string Folder, string Treatment)? Destination { get; set; }

        /// <summary>
        /// The file written as soon as the components are built, when the run mode has said where: a run that fails on the
        /// way leaves it. Written again with the treatment's other files, once the run is over. Never takes the run down.
        /// </summary>
        public static void WriteBeforeSteps(Run run)
        {
            // used once: a run that no mode announced — a calibration's, say — must not write under another's name
            var destination = Destination;
            Destination = null;
            if (destination == null || !OutputTree.Enabled) return;
            try { Write(run, destination.Value.Folder, destination.Value.Treatment); }
            catch (Exception e) { Console.Error.WriteLine("Writing the resolved run failed: " + e.Message); }
        }

        /// <summary>The treatment's file, <c>Resolved/&lt;treatment&gt;.xml</c> in its folder.</summary>
        public static void Write(Run run, string folder, string treatment)
        {
            var into = Path.Combine(folder, Folder);
            Directory.CreateDirectory(into);
            new XDocument(new XDeclaration("1.0", "utf-8", null), Document(run, treatment))
                .Save(Path.Combine(into, treatment + ".xml"));
        }

        private static XElement Document(Run run, string treatment)
        {
            var model = DeclaredStep.Running ?? DeclaredStep.ForLoadedProject();
            lock (_parameters)
            {
                return new XElement("run", new XAttribute("name", treatment), new XAttribute("contract", Contract),
                    new XElement("platform", new XAttribute("name", "MOSAIC"), new XAttribute("version", ProjectFile.Version),
                                 new XAttribute("build", ProjectFile.Build),
                                 new XAttribute("fingerprint", Fingerprint(typeof(ResolvedRun).Assembly.Location))),
                    Registry(model),
                    Model(model),
                    new XElement("packages", _packages.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase).Select(Package)),
                    Project(),
                    Options(model, run),
                    Parameters());
            }
        }

        // ------------------------------------------------------------------ what was read

        private static XElement Registry(DeclaredStep model)
        {
            var registry = Path.Combine(AppContext.BaseDirectory, "registry");
            var formats = Path.Combine(registry, FormatRegistry.Folder);
            return new XElement("registry",
                List("moments", $"{MomentRegistry.Contract} {MomentRegistry.Version}", Path.Combine(registry, MomentRegistry.FileName)),
                Directory.Exists(formats)
                    ? Directory.GetFiles(formats, "*.txt").OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                               .Select(f => List("format", $"{FormatRegistry.Contract} {FormatRegistry.Version}", f))
                    : null,
                List("calendars", StageCalendarRegistry.Contract, StageCalendarRegistry.Shipped),
                List("species", SpeciesRegistry.Contract, SpeciesRegistry.Shipped),
                File.Exists(DeclaredStep.PlatformOutputsFile)
                    ? new XElement("outputs", new XAttribute("file", Path.GetFileName(DeclaredStep.PlatformOutputsFile)),
                                   new XAttribute("fingerprint", Fingerprint(DeclaredStep.PlatformOutputsFile)))
                    : null);
        }

        private static XElement List(string kind, string contract, string file) =>
            new(kind, new XAttribute("contract", contract), new XAttribute("file", Path.GetFileName(file)),
                new XAttribute("fingerprint", Fingerprint(file)));

        private static XElement Model(DeclaredStep model)
        {
            if (model == null) return new XElement("model");
            var (baseModel, pinned, installed, own) = model.Versions;
            var file = model.ComponentsFile;
            return new XElement("model",
                new XAttribute("file", file ?? ""), Said("version", own), new XAttribute("fingerprint", Fingerprint(file)),
                baseModel == null ? null : new XElement("startsFrom", new XAttribute("name", baseModel), Said("version", installed),
                                                        Said("pinned", pinned)),
                model.Drift == null ? null : new XElement("drift", model.Drift),
                ComponentSelection.BasesOf(file).Select(b => new XElement("base", new XAttribute("file", b),
                                                                          new XAttribute("fingerprint", Fingerprint(b)))),
                DeclaredStep.OutputsFilesOf(file).Select(o => new XElement("outputs", new XAttribute("file", o),
                                                                           new XAttribute("fingerprint", Fingerprint(o)))));
        }

        private static XElement Package(KeyValuePair<string, (string Version, string Assembly)> package)
        {
            var folder = Mosaic.Components.PackageLibrary.Root() is { } root ? Path.Combine(root, package.Key) : null;
            var branchements = folder != null && Directory.Exists(folder) ? Directory.GetFiles(folder, "*.component.xml") : Array.Empty<string>();
            return new XElement("package", new XAttribute("name", package.Key), Said("version", package.Value.Version),
                branchements.Length == 1 ? new XAttribute("branchement", Fingerprint(branchements[0])) : null,
                string.IsNullOrEmpty(package.Value.Assembly) ? null
                    : new XElement("code", new XAttribute("file", Path.GetFileName(package.Value.Assembly)),
                                   new XAttribute("fingerprint", Fingerprint(package.Value.Assembly))));
        }

        private static XElement Project()
        {
            var project = ProjectFile.This;
            if (project == null) return new XElement("project");
            return new XElement("project", new XAttribute("file", project.Path ?? ""), new XAttribute("fingerprint", Fingerprint(project.Path)),
                project.FileContainer.CropLibraries.Select(library =>
                    new XElement("crops", new XAttribute("file", library.Path), new XAttribute("fingerprint", Fingerprint(library.Path)))));
        }

        // ------------------------------------------------------------------ what the run was given

        private static XElement Options(DeclaredStep model, Run run)
        {
            if (model == null) return new XElement("options");
            var origins = model.OptionOrigins();
            return new XElement("options", run.Options.OrderBy(o => o.Key, StringComparer.Ordinal).Select(o =>
                new XElement("option", new XAttribute("name", o.Key), new XAttribute("value", Text(o.Value)),
                             new XAttribute("from", origins.TryGetValue(o.Key, out var from) ? from : ""))));
        }

        private static XElement Parameters() =>
            new("parameters", _order.GroupBy(k => k.Item1).Select(component =>
                new XElement("component", new XAttribute("name", component.Key), component.Select(k =>
                    new XElement("parameter", new XAttribute("name", k.Item2), new XAttribute("value", Text(_parameters[k].Value)),
                                 new XAttribute("from", _parameters[k].Origin ?? ""))))));

        // ------------------------------------------------------------------ helpers

        private static XAttribute Said(string name, string value) => string.IsNullOrEmpty(value) ? null : new XAttribute(name, value);

        /// <summary>A value as text, the same on every machine: numbers in the invariant culture, round-trip.</summary>
        private static string Text(object value) => value switch
        {
            null => "",
            double d => d.ToString("R", CultureInfo.InvariantCulture),
            float f => f.ToString("R", CultureInfo.InvariantCulture),
            bool b => b ? "true" : "false",
            DateTime t => t.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            string s => s,
            System.Collections.IEnumerable list => string.Join(" ", list.Cast<object>().Select(Text)),
            IFormattable x => x.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString(),
        };

        /// <summary>The first 16 hexadecimal digits of the SHA-256 of a file; "missing" when there is none.</summary>
        public static string Fingerprint(string file)
        {
            if (string.IsNullOrEmpty(file) || !File.Exists(file)) return "missing";
            try
            {
                using var stream = File.OpenRead(file);
                return Convert.ToHexString(SHA256.HashData(stream)).Substring(0, 16).ToLowerInvariant();
            }
            catch (IOException) { return "unreadable"; }
        }
    }
}
