using System;
using System.Collections.Generic;

using Mosaic.Orchestration;
using Mosaic.Registry;

namespace Mosaic.Ui
{
    /// <summary>
    /// The model's options, as parameters of the components that read them. A package declares an option
    /// (<c>&lt;option name type default&gt;</c>) and reads it by a parameter whose source is the project,
    /// <c>configuration.X</c>. The project's .model.xml sets it; left empty, the package's default decides.
    /// </summary>
    public static class ProjectOptions
    {
        public const string Prefix = OptionDeclaration.Prefix;

        /// <summary>
        /// The options the project's model declares; when it cannot be read (being edited, refused), those of every
        /// installed package.
        /// </summary>
        public static ModelOptions Declarations()
        {
            try { if (DeclaredStep.ForLoadedProject() is { } model) return model.Declared; }
            catch (Exception) { }
            try { return ModelOptions.Of(ComponentRegistry.Load().Components, new List<string>()); }
            catch (Exception) { return ModelOptions.None; }
        }

        private static OptionDeclaration Declaration(string name) =>
            Declarations().Declared.TryGetValue(name ?? "", out var option) ? option : null;

        /// <summary>Whether a parameter's reference names an option of the model.</summary>
        public static bool IsOption(string reference) =>
            reference != null && reference.StartsWith(Prefix, StringComparison.Ordinal);

        /// <summary>The option a reference names: <c>configuration.UseTAir</c> → <c>UseTAir</c>.</summary>
        public static string NameOf(string reference) => IsOption(reference) ? reference.Substring(Prefix.Length) : reference ?? "";

        /// <summary>What the option is without the .model.xml: the package's default.</summary>
        public static string Without(string name) =>
            Declaration(name) is { } option ? Shown(option.Current(option.Default)) + "  (default)" : "";

        /// <summary>What the option is in a run of the project: the .model.xml's, else what it is without it.</summary>
        public static string Effective(ComponentBench bench, string name)
        {
            var set = bench?.OptionOf(name) ?? "";
            return set.Length > 0 ? set : Without(name);
        }

        /// <summary>Why a value cannot be the option's; empty when it can, or when nothing is set.</summary>
        public static string Refusal(string name, string value) =>
            string.IsNullOrWhiteSpace(value) ? "" : Declarations().Refusal(name, value.Trim()) ?? "";

        /// <summary>The values to offer: those the package lists, or its default.</summary>
        public static IReadOnlyList<string> Choices(string name)
        {
            if (Declaration(name) is not { } option) return Array.Empty<string>();
            if (option.Choices.Count > 0) return option.Choices;
            return option.Default.Length > 0 ? new[] { option.Default } : Array.Empty<string>();
        }

        private static string Shown(string text) => text.Length == 0 ? "empty" : text;
    }
}
