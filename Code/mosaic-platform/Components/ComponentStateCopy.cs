using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Mosaic.Components
{
    /// <summary>
    /// How a probe's component takes the state of the component it probes: the domain objects of the call, one by one.
    ///
    /// <para><b>Why.</b> <c>EnvirotypingProbes</c> copies the SimulationRun, sets an unlimited-stress flag and runs
    /// ONE step. The probe needs the crop and the soil exactly as they stand; a freshly built component would answer
    /// from a virgin state. Structure is rebuilt from the declaration, only state moves.</para>
    ///
    /// <para><b>What is state.</b> Plain data, and the domain classes: CROP2ML's and the bundles' through their
    /// (T, bool) copy constructor, BioMA's (<c>IDomainClass</c>) through their (T) one — shallow for lists where
    /// they are, exactly as they always have been. <b>Everything else keeps the target's own value</b>: a strategy
    /// is code plus parameters, already loaded by the fresh component, and copying one makes it re-read its
    /// parameters and throw.</para>
    ///
    /// <para>The reflection is cached per type: seven probes a step, every component.</para>
    /// </summary>
    internal static class ComponentStateCopy
    {
        private static readonly ConcurrentDictionary<Type, bool> _plainDictionary = new();
        private static readonly ConcurrentDictionary<Type, bool> _domainObject = new();
        private static readonly ConcurrentDictionary<Type, ConstructorInfo> _stateCopyConstructor = new();
        private static readonly ConcurrentDictionary<Type, ConstructorInfo> _domainCopyConstructor = new();

        public static object Of(object value, object fallback)
        {
            switch (value)
            {
                case null: return null;
                case string: return value;
                case double[] a: return a.ToArray();
                case int[] a: return a.ToArray();
                case bool[] a: return a.ToArray();
                case List<double> l: return new List<double>(l);
                case List<int> l: return new List<int>(l);
                case List<bool> l: return new List<bool>(l);
            }

            var type = value.GetType();

            // a dictionary of plain values is state as much as an array is
            if (IsDictionaryOfPlainValues(type))
                return Activator.CreateInstance(type, value);

            if (type.IsValueType) return value;

            // CROP2ML's state, and every bundle: a (T, bool) copy constructor. Every strategy has only (T); the
            // guard states the rule rather than relying on it.
            var deepCopy = StateCopyConstructor(type);
            if (deepCopy != null)
                return deepCopy.Invoke(new[] { value, (object)true });

            if (IsDomainObject(type))
            {
                var copyConstructor = DomainCopyConstructor(type);
                if (copyConstructor != null) return copyConstructor.Invoke(new[] { value });
                if (value is ICloneable cloneable) return cloneable.Clone();
            }

            // not state: the target keeps what its own construction gave it
            return fallback;
        }

        private static ConstructorInfo StateCopyConstructor(Type type) =>
            _stateCopyConstructor.GetOrAdd(type, t =>
            {
                var constructor = t.GetConstructor(new[] { t, typeof(bool) });
                return constructor != null && !IsStrategy(t) ? constructor : null;
            });

        private static ConstructorInfo DomainCopyConstructor(Type type) =>
            _domainCopyConstructor.GetOrAdd(type, t => t.GetConstructor(new[] { t }));

        private static bool IsDictionaryOfPlainValues(Type type) =>
            _plainDictionary.GetOrAdd(type, t =>
                t.IsGenericType
                && t.GetGenericTypeDefinition() == typeof(Dictionary<,>)
                && t.GetGenericArguments().All(a => a.IsValueType));

        /// <summary>Code rather than state: a class that computes.</summary>
        private static bool IsStrategy(Type type) =>
            type.GetMethod("Estimate") != null || type.GetMethod("CalculateModel") != null;

        /// <summary>A BioMA domain class — the package's state, as opposed to its strategy.</summary>
        private static bool IsDomainObject(Type type) =>
            _domainObject.GetOrAdd(type, t => t.GetInterfaces().Any(i => i.Name == "IDomainClass"));
    }
}
