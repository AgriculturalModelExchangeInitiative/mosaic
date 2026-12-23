using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Mosaic.Kiosk;
using Mosaic.Project;
using Mosaic.Registry;
using Mosaic.Simulation;

namespace Mosaic.Components
{
    /// <summary>
    /// A variable of the package as the declaration names it, resolved once: the argument that holds
    /// it, the properties to walk, and the element of the last one when it is a table.
    /// </summary>
    internal sealed record PackageVariable(string Written, int Argument, PropertyInfo[] Path, int? Index)
    {
        public Type Type => Index == null
            ? Path[^1].PropertyType
            : Path[^1].PropertyType.IsArray
                ? Path[^1].PropertyType.GetElementType()
                : Path[^1].PropertyType.GetGenericArguments().FirstOrDefault() ?? typeof(object);
    }

    /// <summary>One input of a package, fed from the kiosk through its link's transformation.</summary>
    internal sealed record BoundInput(VariableInfo Variable, bool PreviousStep, LinkTransform Transform, PackageVariable Target,
                                          VariableInfo Until = null);

    /// <summary>A constant input of the component, already converted to the variable's type.</summary>
    internal sealed record BoundConstant(PackageVariable Target, object Value);

    /// <summary>One output of a package, published on the kiosk.</summary>
    internal sealed record BoundOutput(VariableInfo Variable, PackageVariable Source);

    /// <summary>A variable of this step's state handed each morning to the previous step's.</summary>
    internal sealed record BoundCarry(PackageVariable From, PackageVariable To, bool Copy);

    /// <summary>An argument of an Init of its own, fed once from the kiosk by its name.</summary>
    internal sealed record InitArgument(string Name, VariableInfo Variable, LinkTransform Transform);

    /// <summary>
    /// A component that calls its package itself — no adapter, nothing written for that package in
    /// the platform. What the adapter used to know is the component's declaration: the method to call, the
    /// variable of the package each kiosk key feeds or is read from, and where each parameter's value
    /// comes from.
    ///
    /// <para><b>One component, one instance, one state.</b> Two components on the same package — its two
    /// passes — each build their own package and their own domain objects. Nothing passes from one to
    /// the other except through the kiosk, so whatever a pass needs from the other is a declared link,
    /// ordered by the map and checked by it: a variable has one writer, or the step is refused.</para>
    ///
    /// <para><b>The package keeps its own memory.</b> Its domain objects live as long as the run and
    /// are never copied from one step to the next by this class. Each step, the declared inputs are set
    /// from the kiosk — the previous step's value where the input says so — the method is called, and the
    /// declared outputs are published as deep copies, so that nothing on the kiosk changes behind a
    /// reader's back.</para>
    ///
    /// <para><b>Any shape of call.</b> CROP2ML takes <c>(s, s1, r, a, ex)</c>, BioMA its domain objects
    /// in its own order and an <c>ActEvents</c>: each argument is built from its type, and an argument
    /// nothing can be built for — the <c>ActEvents</c> — is passed null. A second argument of the same
    /// type as an earlier one is the previous step's: a variable is looked for there only when the declaration
    /// writes <c>s1.x</c>.</para>
    ///
    /// <para><b>The previous step's state.</b> BioMA leaves it to its host to hand the second domain object
    /// the previous step's values each morning. What it reads there is declared as a carry — the object itself,
    /// or its own copy — and nothing else: the rest of the previous step's state is the package's own.</para>
    ///
    /// <para><b>An Init of its own.</b> One that does not take the daily arguments — BioMA's phenology
    /// takes the sowing date and the thermal times at sowing — gets the daily argument of each of its
    /// domain types, the init input named after each of its other parameters, and an empty value for
    /// what nothing names.</para>
    ///
    /// <para><b>The branchement.</b> A variable is written <c>x</c>, <c>s1.x</c>, <c>a.b</c> for a
    /// property of a property, and <c>x[i]</c> for one element of a table. What the link does to the
    /// value on the way — an element, a factor, an offset — is its <see cref="LinkTransform"/>. That is
    /// all: what needs more than that is a unit of a package, not a link.</para>
    /// </summary>
    public sealed class MosaicComponent
    {
        private const int MaxArguments = 6;

        private readonly ComponentDeclaration _declaration;

        // configured once, from the declared parameters: a probe keeps its own, built the same way
        private readonly object _package;
        private readonly MethodInfo _method;

        // inside a MOSAIC composite, the unit it calls on the package's composite (ComponentDeclaration.CallsUnit): the
        // composite's field that holds it, and its daily method; null for the package's own method
        private readonly FieldInfo _unitField;
        private readonly MethodInfo _unitMethod;
        private readonly MethodInfo _init;
        private readonly bool _initOfItsOwn;
        private readonly int _count;

        // the arguments of the call, a field each so that a probe is handed a copy of every one
        private object _a0, _a1, _a2, _a3, _a4, _a5;

        private readonly List<BoundInput> _inputs = new();
        private readonly List<BoundInput> _initialInputs = new();
        private readonly List<BoundConstant> _constants = new();
        private readonly List<BoundOutput> _outputs = new();
        private readonly List<BoundCarry> _carries = new();
        private readonly List<(PackageVariable List, PackageVariable Entry)> _probeShares = new();
        private readonly List<PackageVariable> _probeResets = new();
        private readonly List<InitArgument> _initArguments = new();
        private readonly Dictionary<string, object> _initValues = new();

        /// <summary>An argument of the Init of its own given by the project rather than read off the board: the soil profile, say.</summary>
        private readonly Dictionary<string, object> _initConstants = new(StringComparer.Ordinal);

        // the component whose package and domain objects this one calls (ComponentDeclaration.Instance), or null
        private readonly MosaicComponent _partner;

        /// <summary>The keys an entry reads: its own, and the end of its window.</summary>
        private static IEnumerable<string> Keys(ComponentInput input) =>
            string.IsNullOrWhiteSpace(input.Until) ? new[] { input.Key } : new[] { input.Key, input.Until };

        public MosaicComponent(ComponentDeclaration declaration, RunConfiguration link, MosaicComponent partner = null)
        {
            _declaration = declaration;
            _partner = partner;

            // the host's own steps (the simulation's management) name their class in the model itself; a package
            // names its assembly, built under Components
            var name = declaration.MethodOrDefault;
            var own = typeof(MosaicComponent).Assembly.GetType(declaration.PackageComponent);
            List<Type> candidates;
            if (own != null)
                candidates = Daily(own, name) != null ? new List<Type> { own } : new List<Type>();
            else
            {
                var assembly = PackageLibrary.Load(declaration.PackageComponent)
                    ?? throw Refused($"no build of the package “{declaration.PackageComponent}” was found, "
                                     + $"neither beside the executable nor under {PackageLibrary.Root() ?? "a folder " + PackageLibrary.FolderName}. "
                                     + "Build the solution.");
                candidates = assembly.GetExportedTypes()
                    .Where(t => t.IsClass && !t.IsAbstract && Daily(t, name) != null)
                    .ToList();
            }
            if (candidates.Count == 0)
                throw Refused($"no class of “{declaration.PackageComponent}” has a method {name} that takes its domain objects.");
            // one unit of the package, rather than its composite: the package cut where an arbitrator stands
            if (!string.IsNullOrWhiteSpace(declaration.Unit))
            {
                var units = candidates.Where(t => t.Name == declaration.Unit).ToList();
                if (units.Count == 0)
                    throw Refused($"“{declaration.PackageComponent}” has no unit “{declaration.Unit}” with a method {name} "
                                  + $"({string.Join(", ", candidates.Select(t => t.Name))}).");
                candidates = units;
            }

            // The composite, when the assembly also exports the units or strategies it calls — with the
            // same entry point, in BioMA as in CROP2ML. It is the one that holds the others.
            int Composes(Type t) => t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                                     .Count(f => candidates.Contains(f.FieldType));
            var type = candidates
                .OrderByDescending(Composes)
                .ThenByDescending(t => t.Name.EndsWith("Component", StringComparison.Ordinal))
                .First();

            _method = Daily(type, name);
            var types = _method.GetParameters().Select(p => p.ParameterType).ToArray();
            if (!string.IsNullOrWhiteSpace(declaration.CallsUnit))
            {
                var unit = declaration.CallsUnit.Trim();
                _unitField = type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                                 .FirstOrDefault(f => f.FieldType.Name == unit);
                if (_unitField == null)
                    throw Refused($"the composite {type.Name} of “{declaration.PackageComponent}” holds no unit “{unit}”.");
                _unitMethod = Daily(_unitField.FieldType, ComponentDeclaration.CalculateModel);
                if (_unitMethod == null || !SameSignature(_unitMethod, types))
                    throw Refused($"the unit “{unit}” of “{declaration.PackageComponent}” has no {ComponentDeclaration.CalculateModel} "
                                  + $"that takes the domain objects of its composite {type.Name}.");
            }
            _count = types.Length;
            _init = type.GetMethod("Init", types) ?? InitOfItsOwn(type);
            _initOfItsOwn = _init != null && !SameSignature(_init, types);
            var initNames = _initOfItsOwn
                ? _init.GetParameters().Select(p => p.Name).ToHashSet()
                : new HashSet<string>();

            if (partner == null)
            {
                _package = Activator.CreateInstance(type);
                for (int i = 0; i < _count; i++) SetArgument(i, New(types[i]));
            }
            else
            {
                // the partner's package and domain objects: one state, two passes; the partner alone initialises it
                if (partner._package.GetType() != type)
                    throw Refused($"“{partner.ComponentId}” does not call the same package ({partner._package.GetType().Name}).");
                if (!partner._method.GetParameters().Select(p => p.ParameterType).SequenceEqual(types))
                    throw Refused($"“{partner.ComponentId}” does not call its package with the same domain objects.");
                _package = partner._package;
                for (int i = 0; i < _count; i++) SetArgument(i, partner.Argument(i));
                _init = null;
                _initOfItsOwn = false;
            }

            Mosaic.Outputs.ResolvedRun.Called(declaration, type.Assembly.Location);
            foreach (var parameter in declaration.Parameters)
                SetParameter(type, parameter, link);

            foreach (var input in declaration.Inputs.Where(i => !string.IsNullOrWhiteSpace(i.Var)))
            {
                // read only when the treatment sets what makes it needed: the parameters are set just above
                if (input.WhenParameters.Count > 0 && !input.WhenParameters.Any(p => IsOn(type, p)))
                {
                    _skipped.Add(input.Key);
                    continue;
                }
                if (input.WhenParameters.Count > 0 && !input.IsConstant) _neededByCondition.Add((input.Key, input.When));

                if (input.Init && initNames.Contains(input.Var.Trim()))
                {
                    if (input.IsConstant)
                        _initConstants[input.Var.Trim()] = input.Project != null ? input.Link.Apply(Definition(input.Project, link)) : input.Value;
                    else
                        _initArguments.Add(new InitArgument(input.Var.Trim(), KnownVariables.Of(input.Key), input.Link));
                    continue;
                }

                var target = Resolve(input.Var, types);
                if (input.IsConstant)
                    _constants.Add(new BoundConstant(target, Convert(
                        input.Project != null ? input.Link.Apply(Definition(input.Project, link)) : input.Value, target.Type)));
                else
                    (input.Init ? _initialInputs : _inputs)
                        .Add(new BoundInput(KnownVariables.Of(input.Key), input.PreviousStep, input.Link, target,
                                                string.IsNullOrWhiteSpace(input.Until) ? null : KnownVariables.Of(input.Until)));
            }

            foreach (var key in declaration.Outputs)
            {
                if (!declaration.OutputVariables.TryGetValue(key, out var variable))
                    throw Refused($"the output “{key}” does not say which package variable it publishes (var).");

                _outputs.Add(new BoundOutput(KnownVariables.Of(key), Resolve(variable, types)));
            }

            // the fluxes it publishes, as its package declares them (variablecategory="rate"): what a step it does not run
            // gives — nothing —, where a state, a reserve, keeps its value; the previous step's copy (s1.) is a state
            var categories = PackageUnits.Of(declaration.PackageComponent).Categories;
            Rates = declaration.Outputs
                .Where(key => declaration.OutputVariables.TryGetValue(key, out var v) && !v.Trim().StartsWith("s1.", StringComparison.Ordinal)
                              && categories.TryGetValue(PackageUnits.CompositeVariable(v), out var category) && category == "rate")
                .ToList();

            foreach (var carry in declaration.Carries)
            {
                var from = Resolve(carry.Var, types);
                var to = Resolve("s1." + carry.Var, types);
                if (from.Argument == to.Argument)
                    throw Refused($"“{carry.Var}”: no state from the previous step to carry it into.");
                if (carry.Copy && !typeof(IList).IsAssignableFrom(from.Type) && from.Type.GetConstructor(new[] { from.Type }) == null)
                    throw Refused($"“{carry.Var}” ({from.Type.Name}) cannot be copied: neither list nor copy constructor.");
                _carries.Add(new BoundCarry(from, to, carry.Copy));
            }

            foreach (var share in declaration.ProbeShares)
            {
                var list = Resolve(share.List, types);
                if (!typeof(IList).IsAssignableFrom(list.Type))
                    throw Refused($"“{share.List}” ({list.Type.Name}) is shared with the probes but is not a list.");
                _probeShares.Add((list, Resolve(share.Entry, types)));
            }

            foreach (var reset in declaration.ProbeResets)
            {
                var variable = Resolve(reset.Var, types);
                if (!typeof(IList).IsAssignableFrom(variable.Type) && !variable.Type.IsValueType)
                    throw Refused($"“{reset.Var}” ({variable.Type.Name}) is reset in the probes but is neither a number nor a list.");
                _probeResets.Add(variable);
            }

            Reads = declaration.Inputs.Where(i => !i.IsConstant && !i.Init && !i.PreviousStep)
                .SelectMany(Keys).Select(KnownVariables.Of).Distinct().ToList();
            ReadsFromPreviousStep = declaration.Inputs.Where(i => !i.IsConstant && !i.Init && i.PreviousStep)
                .SelectMany(Keys).Select(KnownVariables.Of).Distinct().ToList();
            Writes = _outputs.Select(o => o.Variable).ToList();
        }

        public string ComponentId => _declaration.Name;

        /// <summary>
        /// The keys of the fluxes it publishes (its package's <c>variablecategory="rate"</c>): a step it does not run, they
        /// are nothing, not the previous step's. Empty for a package that declares no category (BioMA, a host step).
        /// </summary>
        public IReadOnlyList<string> Rates { get; }

        private readonly List<string> _skipped = new();

        /// <summary>The inputs read because their condition is on for this run's treatment, and the condition.</summary>
        public IReadOnlyList<(string Key, string When)> NeededByCondition => _neededByCondition;

        private readonly List<(string Key, string When)> _neededByCondition = new();

        /// <summary>
        /// Whether a parameter of the package, as this run set it, is on: true, non-zero, a list not empty. A name the
        /// package does not have is refused: a condition must name what decides it.
        /// </summary>
        private bool IsOn(Type type, string parameter)
        {
            var property = type.GetProperty(parameter, BindingFlags.Public | BindingFlags.Instance)
                           ?? throw Refused($"the condition “when=\"{parameter}\"” names no parameter of the package.");
            return property.GetValue(_package) switch
            {
                null => false,
                bool b => b,
                string s => !string.IsNullOrWhiteSpace(s) && s != "0",
                System.Collections.ICollection c => c.Count > 0,
                IConvertible n => System.Convert.ToDouble(n, System.Globalization.CultureInfo.InvariantCulture) != 0,
                _ => true,
            };
        }
        public IReadOnlyCollection<VariableInfo> Reads { get; }
        public IReadOnlyCollection<VariableInfo> ReadsFromPreviousStep { get; }
        public IReadOnlyCollection<VariableInfo> Writes { get; }

        /// <summary>Every output is on the kiosk before the first step: a reader of the previous step's finds it.</summary>
        public IReadOnlyCollection<VariableInfo> InitialWrites => Writes;

        /// <summary>What it reads at its Init: its inputs marked init, and its Init's own arguments.</summary>
        public IReadOnlyCollection<VariableInfo> InitialReads =>
            _initialInputs.Select(i => i.Variable).Concat(_initArguments.Select(a => a.Variable)).ToList();

        public void Initialize(DictionaryKiosk kiosk)
        {
            SetConstants();
            Feed(kiosk, _initialInputs);
            foreach (var argument in _initArguments)
                _initValues[argument.Name] = argument.Transform.Apply(kiosk.Get<object>(argument.Variable));
            foreach (var (name, value) in _initConstants)
                _initValues[name] = value;
            if (_init != null) CallInit();
            Publish(kiosk);
        }

        /// <summary>
        /// A probe's component takes the state of the component it probes: the domain objects of the call, each copied
        /// as <see cref="ComponentStateCopy"/> says. The package itself keeps its own, built from the same
        /// declaration with its parameters loaded.
        /// </summary>
        public void TakeStateFrom(MosaicComponent source)
        {
            if (source._declaration.Name != _declaration.Name)
                throw new InvalidOperationException(
                    $"Cannot take the state of {source._declaration.Name} into {_declaration.Name}: "
                    + "the two steps were not built alike.");

            if (_partner != null)
            {
                // the partner has taken the state already: the same objects again
                for (int i = 0; i < _count; i++) SetArgument(i, _partner.Argument(i));
                return;
            }

            _a0 = ComponentStateCopy.Of(source._a0, _a0);
            _a1 = ComponentStateCopy.Of(source._a1, _a1);
            _a2 = ComponentStateCopy.Of(source._a2, _a2);
            _a3 = ComponentStateCopy.Of(source._a3, _a3);
            _a4 = ComponentStateCopy.Of(source._a4, _a4);
            _a5 = ComponentStateCopy.Of(source._a5, _a5);
        }

        /// <summary>Whether a list of this component was shared with the published envirotyping probes (see <see cref="ComponentProbeShare"/>).</summary>
        public bool SharesWithProbes => _probeShares.Count > 0;

        /// <summary>
        /// What a probe's step left in a list the published code shared with it (G6b): the entry the crop's list was
        /// waiting for goes in, and the probe's own entry takes its place — so the crop's next step, and the next probe,
        /// open on the list the published code had. Called on the crop's component, after each probe, in the probes' order.
        /// </summary>
        /// <summary>
        /// A probe's copy, as the published copy of the universe made it (G6): the states it did not copy are 0 (see
        /// <see cref="ComponentProbeReset"/>). Called on the probe's component, once it has taken the crop's state.
        /// </summary>
        public void ForgetAsPublishedProbe()
        {
            foreach (var variable in _probeResets)
            {
                var value = Get(variable);
                if (value is IList list)
                {
                    var zeros = (IList)Activator.CreateInstance(list.GetType(), list is Array ? new object[] { list.Count } : Array.Empty<object>());
                    if (!(list is Array)) for (int i = 0; i < list.Count; i++) zeros.Add(ElementDefault(list));
                    Set(variable, zeros);
                }
                else if (value != null) Set(variable, Activator.CreateInstance(value.GetType()));
            }
        }

        public void TakeFromProbe(MosaicComponent probe)
        {
            foreach (var (list, entry) in _probeShares)
            {
                ((IList)Get(list)).Add(Get(entry));
                Set(entry, probe.Get(entry));
            }
        }

        public void Estimate(DictionaryKiosk kiosk)
        {
            long t = Mosaic.Runs.StepCost.Now;
            CarryPreviousStep();
            SetConstants();
            Mosaic.Runs.StepCost.Add("executor: the previous step and constants", t);
            t = Mosaic.Runs.StepCost.Now;
            Feed(kiosk, _inputs);
            Mosaic.Runs.StepCost.Add("executor: inputs", t);
            t = Mosaic.Runs.StepCost.Now;
            if (_unitMethod != null) Call(_unitMethod, _unitField.GetValue(_package));
            else Call(_method);
            Mosaic.Runs.StepCost.Add("executor: package call", t);
            t = Mosaic.Runs.StepCost.Now;
            Publish(kiosk);
            Mosaic.Runs.StepCost.Add("executor: outputs", t);
        }

        private static string Describe(object value) => value switch
        {
            double x => x.ToString("R", CultureInfo.InvariantCulture),
            IEnumerable e when value is not string => "[" + string.Join(" ", e.Cast<object>().Select(Describe)) + "]",
            null => "null",
            _ => System.Convert.ToString(value, CultureInfo.InvariantCulture),
        };

        // ------------------------------------------------------------------ the call

        /// <summary>The declared inputs, from the kiosk through their links, into the package.</summary>
        private void Feed(DictionaryKiosk kiosk, IEnumerable<BoundInput> inputs)
        {
            foreach (var input in inputs)
            {
                var value = input.PreviousStep
                    ? kiosk.GetFromPreviousStep<object>(input.Variable)
                    : kiosk.Get<object>(input.Variable);
                // a window: from the stage reached until the other one is
                if (input.Until != null)
                    value = (bool)value && !(input.PreviousStep
                        ? kiosk.GetFromPreviousStep<bool>(input.Until)
                        : kiosk.Get<bool>(input.Until));

                try
                {
                    value = input.Transform.Apply(value);
                    Set(input.Target, Convert(value, input.Target.Type));
                }
                catch (Exception e) when (e is InvalidCastException or FormatException or OverflowException
                                              or ArgumentOutOfRangeException or IndexOutOfRangeException)
                {
                    throw new InvalidOperationException(
                        $"{ComponentId}: “{input.Variable.Key}”"
                        + (input.Transform.IsNone ? "" : " (" + input.Transform.Describe() + ")")
                        + $" is a {value?.GetType().Name ?? "null"}, which the variable {input.Target.Written} "
                        + $"({input.Target.Type.Name}) cannot receive.", e);
                }
            }
        }

        private void Call(MethodInfo method, object target = null)
        {
            var arguments = new object[_count];
            for (int i = 0; i < _count; i++) arguments[i] = Argument(i);

            try
            {
                method.Invoke(target ?? _package, arguments);
            }
            catch (TargetInvocationException e) when (e.InnerException != null)
            {
                // the package's own exception, not the reflection wrapper around it
                ExceptionDispatchInfo.Capture(e.InnerException).Throw();
            }
        }

        /// <summary>Init, with the daily arguments or with its own.</summary>
        private void CallInit()
        {
            if (!_initOfItsOwn)
            {
                Call(_init);
                return;
            }

            var parameters = _init.GetParameters();
            var types = _method.GetParameters().Select(p => p.ParameterType).ToArray();
            var arguments = new object[parameters.Length];
            for (int i = 0; i < parameters.Length; i++)
            {
                var type = parameters[i].ParameterType;
                int daily = Array.IndexOf(types, type);
                arguments[i] = daily >= 0 ? Argument(daily)
                    : _initValues.TryGetValue(parameters[i].Name, out var value) ? Convert(value, type)
                    : type.IsValueType ? Activator.CreateInstance(type)
                    : New(type);
            }

            try
            {
                _init.Invoke(_package, arguments);
            }
            catch (TargetInvocationException e) when (e.InnerException != null)
            {
                ExceptionDispatchInfo.Capture(e.InnerException).Throw();
            }
        }

        /// <summary>The previous step's state is this step's as the step before left it: the declared carries.</summary>
        private void CarryPreviousStep()
        {
            foreach (var carry in _carries)
            {
                var value = Get(carry.From);
                if (carry.Copy && value != null)
                    value = value is IList ? Convert(value, value.GetType()) : Activator.CreateInstance(value.GetType(), value);
                Set(carry.To, value);
            }
        }

        private void SetConstants()
        {
            foreach (var constant in _constants)
                Set(constant.Target, Convert(constant.Value, constant.Target.Type));
        }

        private void Publish(DictionaryKiosk kiosk)
        {
            foreach (var output in _outputs)
            {
                var value = Get(output.Source);
                kiosk.Set(output.Variable, value == null ? null : Convert(value, value.GetType()));
            }
        }

        /// <summary>An argument of the call; -1 is the package itself.</summary>
        private object Argument(int index) => index switch
        {
            -1 => _package,
            0 => _a0,
            1 => _a1,
            2 => _a2,
            3 => _a3,
            4 => _a4,
            _ => _a5,
        };

        private void SetArgument(int index, object value)
        {
            switch (index)
            {
                case 0: _a0 = value; break;
                case 1: _a1 = value; break;
                case 2: _a2 = value; break;
                case 3: _a3 = value; break;
                case 4: _a4 = value; break;
                default: _a5 = value; break;
            }
        }

        // ------------------------------------------------------------------ variables

        private object Get(PackageVariable variable)
        {
            var holder = Holder(variable);
            var value = holder == null ? null : PropertyAccess.Get(variable.Path[^1], holder);
            return variable.Index is int index && value != null ? Element(value, index) : value;
        }

        private void Set(PackageVariable variable, object value)
        {
            var holder = Holder(variable)
                ?? throw new InvalidOperationException($"{ComponentId}: {variable.Written} has no object to be written into.");

            if (variable.Index is not int index)
            {
                PropertyAccess.Set(variable.Path[^1], holder, value);
                return;
            }

            switch (PropertyAccess.Get(variable.Path[^1], holder))
            {
                case Array array: array.SetValue(value, index); break;
                case IList list:
                    // a list the package starts empty — the sources of a transfer — grows to the
                    // element the branchement names; its other elements are named by their own inputs
                    while (list.Count <= index) list.Add(ElementDefault(list));
                    list[index] = value;
                    break;
                default:
                    throw new InvalidOperationException($"{ComponentId}: {variable.Written} is not an array.");
            }
        }

        /// <summary>The zero of a list's element type, to grow it by.</summary>
        private static object ElementDefault(IList list)
        {
            var element = list.GetType().IsGenericType ? list.GetType().GetGenericArguments()[0] : typeof(object);
            return element.IsValueType ? Activator.CreateInstance(element) : null;
        }

        /// <summary>The object that holds the last property of the path.</summary>
        private object Holder(PackageVariable variable)
        {
            object holder = Argument(variable.Argument);
            for (int i = 0; i < variable.Path.Length - 1 && holder != null; i++)
                holder = PropertyAccess.Get(variable.Path[i], holder);
            return holder;
        }

        /// <summary>
        /// The variable a declaration names: <c>x</c>, <c>s1.x</c>, <c>a.b</c>, <c>x[i]</c>. Looked for
        /// in the arguments in their order, a repeated type — the previous step's state — left out unless named.
        /// </summary>
        private PackageVariable Resolve(string written, Type[] types)
        {
            var text = written.Trim();
            int? index = null;
            if (text.EndsWith("]", StringComparison.Ordinal))
            {
                int open = text.LastIndexOf('[');
                if (open < 0 || !int.TryParse(text.Substring(open + 1, text.Length - open - 2), NumberStyles.Integer,
                                              CultureInfo.InvariantCulture, out var at))
                    throw Refused($"“{written}”: the item is written x[0].");
                index = at;
                text = text.Substring(0, open);
            }

            var firsts = Enumerable.Range(0, types.Length)
                .Where(i => Array.IndexOf(types, types[i]) == i && Argument(i) != null)
                .ToList();
            var arguments = firsts;
            if (text.StartsWith("s1.", StringComparison.Ordinal))
            {
                text = text.Substring(3);
                arguments = Enumerable.Range(0, types.Length)
                    .Where(i => Array.IndexOf(types, types[i]) != i && Argument(i) != null)
                    .Take(1)
                    .ToList();
            }

            var names = text.Split('.');
            PropertyInfo[] Walk(Type start)
            {
                var path = new List<PropertyInfo>();
                var type = start;
                foreach (var part in names)
                {
                    var property = type?.GetProperty(part, BindingFlags.Public | BindingFlags.Instance);
                    if (property == null || !property.CanRead) return null;
                    path.Add(property);
                    type = property.PropertyType;
                }
                return path.ToArray();
            }

            foreach (var argument in arguments)
                if (Walk(types[argument]) is { } path)
                    return new PackageVariable(written, argument, path, index);

            // A property of the package itself — a value known only once the run has started, a
            // switch the weather file sets — when none of its domain objects has the variable.
            if (!written.TrimStart().StartsWith("s1.", StringComparison.Ordinal)
                && Walk(_package.GetType()) is { } own)
                    return new PackageVariable(written, -1, own, index);

            throw Refused($"the package has no variable “{written}”.");
        }

        // ------------------------------------------------------------------ parameters

        private void SetParameter(Type type, ComponentParameter parameter, RunConfiguration link)
        {
            var property = type.GetProperty(parameter.Name, BindingFlags.Public | BindingFlags.Instance);
            if (property == null || !property.CanWrite)
                throw Refused($"the package has no parameter “{parameter.Name}”.");

            object raw = parameter.Source switch
            {
                ParameterSource.Constant => parameter.Reference,
                ParameterSource.Project => Definition(parameter.Reference, link),
                _ => link.Parameters.TryGetValue(parameter.FileName, out var value) ? value
                    : parameter.Optional ? double.NaN
                    : throw Refused($"the parameter “{parameter.FileName}” is neither in the variety file nor in the species file."),
            };

            if (!parameter.Link.IsNone)
                raw = parameter.Link.Apply(raw is string text && LinkTransform.TryNumber(text, out var number) ? number : raw);

            var converted = Convert(raw, property.PropertyType);
            property.SetValue(_package, converted);
            Mosaic.Outputs.ResolvedRun.Parameter(_declaration.Name, parameter.Name, converted, Origin(parameter, link));
        }

        /// <summary>Where a parameter's value comes from, said for the run's resolved file (<see cref="Mosaic.Outputs.ResolvedRun"/>).</summary>
        private static string Origin(ComponentParameter parameter, RunConfiguration link) => parameter.Source switch
        {
            ParameterSource.Constant => parameter.SetByModel ? "the model (.model.xml)" : "its package's branchement",
            ParameterSource.Project when parameter.Reference?.StartsWith(OptionDeclaration.Prefix, StringComparison.Ordinal) == true
                => "option " + parameter.Reference.Substring(OptionDeclaration.Prefix.Length),
            ParameterSource.Project => "the project: " + parameter.Reference,
            _ => link.Run.VarietyDef?.ParamValue?.ContainsKey(parameter.FileName) == true ? $"the variety file ({link.Run.VarietyDef.Name}): {parameter.FileName}"
                : link.Parameters.ContainsKey(parameter.FileName) ? $"the species file ({link.Run.ParameterDef?.Name}): {parameter.FileName}"
                : "absent (optional)",
        };

        /// <summary><c>management.X</c>, <c>site.X</c>, <c>soil.X</c>, <c>envirotyping.X</c>, <c>configuration.X</c> (the model configuration's switches), <c>run.X</c> (what the run works out from them): the run's definition.</summary>
        private object Definition(string path, RunConfiguration link)
        {
            var dot = path?.IndexOf('.') ?? -1;
            if (dot <= 0) throw Refused($"“{path}” is not a path of the project definition.");

            // an option of the model: declared by its packages, its value set for the run
            if (path.StartsWith(OptionDeclaration.Prefix, StringComparison.Ordinal))
                return link.Options.TryGetValue(path.Substring(OptionDeclaration.Prefix.Length), out var option) ? option
                    : throw Refused($"“{path}”: no package of the model declares that option.");

            var prefix = path.Substring(0, dot);
            if (prefix != "run")
            {
                object item = prefix switch
                {
                    "management" => link.Management,
                    "site" => link.Site,
                    "soil" => link.Soil,
                    "conditions" => link.Envirotyping,
                    _ => throw Refused($"“{path}”: the project has no definition “{prefix}”."),
                };
                // the project as its experiment document names it
                return DocumentFields.TryValue(prefix, item, path.Substring(dot + 1), out var value) ? value
                    : throw Refused($"“{path}” is no field of the experiment document.");
            }

            // what the run itself works out from the project — the phyllochron it fixes, say
            object definition = link;
            // a definition of a definition — run.Run.SowingDate.DayOfYear — one member at a time
            foreach (var name in path.Substring(dot + 1).Split('.'))
            {
                var type = definition?.GetType();
                var property = type?.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
                var field = property == null ? type?.GetField(name, BindingFlags.Public | BindingFlags.Instance) : null;
                if (property == null && field == null)
                    throw Refused($"“{path}” does not exist in the project definition.");
                definition = property != null ? property.GetValue(definition) : field.GetValue(definition);
            }
            return definition;
        }

        private InvalidOperationException Refused(string why) =>
            new($"The component “{_declaration.Name}” cannot call its package: {why}");

        // ------------------------------------------------------------------ shapes and values

        /// <summary>The daily method: that name, returning nothing, every argument a class.</summary>
        /// <summary>The one public Init of the class, when it does not take the daily arguments.</summary>
        private static MethodInfo InitOfItsOwn(Type type)
        {
            var inits = type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Where(m => m.Name == "Init" && m.ReturnType == typeof(void))
                .ToList();
            return inits.Count == 1 ? inits[0] : null;
        }

        private static bool SameSignature(MethodInfo method, Type[] types) =>
            method.GetParameters().Select(p => p.ParameterType).SequenceEqual(types);

        private static MethodInfo Daily(Type type, string name) =>
            type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Where(m => m.Name == name
                            && m.ReturnType == typeof(void)
                            && m.GetParameters().Length is > 0 and <= MaxArguments
                            && m.GetParameters().All(p => p.ParameterType.IsClass))
                .OrderByDescending(m => m.GetParameters().Length)
                .FirstOrDefault();

        /// <summary>A domain object, or null for what cannot be built — the <c>ActEvents</c>.</summary>
        private static object New(Type type)
        {
            if (type.IsAbstract || type.IsInterface || type.Name == "ActEvents") return null;
            try { return Activator.CreateInstance(type); }
            catch (MissingMethodException) { return null; }
        }

        private static object Element(object value, int index) => value switch
        {
            Array array => array.GetValue(index),
            // an element a list does not hold yet — a transfer's draws before its first claim — is zero
            IList list => index < list.Count ? list[index] : ElementDefault(list),
            _ => throw new InvalidCastException($"{value?.GetType().Name ?? "null"} is not an array"),
        };

        /// <summary>
        /// A value of the kiosk, or a constant written in the registry, as the variable wants it.
        /// Containers are always new — lists, tables, dictionaries, all the way down: the package
        /// changes its own in place, and a container it shared with the kiosk would change a published
        /// value. Records and scalars are shared, being immutable.
        /// </summary>
        private static object Convert(object value, Type target)
        {
            if (value == null)
            {
                if (target.IsValueType && Nullable.GetUnderlyingType(target) == null) throw new InvalidCastException("null");
                return null;
            }

            if (value is string text && target != typeof(string) && !target.IsValueType)
            {
                // a collection held empty by the step (value=""): no layer, no leaf
                if (text.Length == 0)
                    return target.IsArray ? Array.CreateInstance(target.GetElementType()!, 0) : Activator.CreateInstance(target);
                // a list written in the registry, its items separated by spaces: an arbitrator's rounds, say
                if (target.IsArray || (target.IsGenericType && target.GetGenericTypeDefinition() == typeof(List<>)))
                    return Convert(text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries)
                                       .Select(w => LinkTransform.TryNumber(w, out var n) ? (object)n : w).ToList(), target);
                throw new InvalidCastException($"“{text}” for a {target.Name}");
            }

            // already of the type wanted: a plain value is itself, a list or an array of plain values the same copy in one
            // piece -- what the general paths below come to, without walking them
            if (value.GetType() == target)
            {
                if (target.IsPrimitive || target.IsEnum || target == typeof(string) || target == typeof(DateTime)) return value;
                if (FlatCopy.TryCopy(value, out var flat)) return flat;
            }

            if (target.IsGenericType && target.GetGenericTypeDefinition() == typeof(Dictionary<,>)
                && value is IDictionary entries)
            {
                var valueType = target.GetGenericArguments()[1];
                var keyType = target.GetGenericArguments()[0];
                var copy = (IDictionary)Activator.CreateInstance(target);
                foreach (DictionaryEntry entry in entries)
                    copy[Convert(entry.Key, keyType)] = Convert(entry.Value, valueType);
                return copy;
            }

            if (target.IsGenericType && target.GetGenericTypeDefinition() == typeof(List<>)
                && value is IEnumerable items && value is not string)
            {
                var item = target.GetGenericArguments()[0];
                var list = (IList)Activator.CreateInstance(target);
                foreach (var x in items) list.Add(Convert(x, item));
                return list;
            }

            if (target.IsArray && value is IEnumerable elements && value is not string)
            {
                var item = target.GetElementType();
                var copied = elements.Cast<object>().Select(x => Convert(x, item)).ToArray();
                var array = Array.CreateInstance(item, copied.Length);
                for (int i = 0; i < copied.Length; i++) array.SetValue(copied[i], i);
                return array;
            }

            // an interface or a base type the container answers to: a copy of the container's own kind
            if (value.GetType() != target && target.IsInstanceOfType(value) && value is IDictionary or IList)
                return Convert(value, value.GetType());

            if (target.IsInstanceOfType(value)) return value;

            return System.Convert.ChangeType(value, Nullable.GetUnderlyingType(target) ?? target, CultureInfo.InvariantCulture);
        }
    }
}
