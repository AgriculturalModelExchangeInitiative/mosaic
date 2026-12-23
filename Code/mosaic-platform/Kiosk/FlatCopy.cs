using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;

namespace Mosaic.Kiosk
{
    /// <summary>
    /// A copy of a list or an array whose elements are plain values -- numbers, booleans, dates, enums, strings -- made
    /// in one piece. The executor's links and the kiosk's snapshot copied them element by element through object
    /// (an instance made by reflection, every element boxed and converted to its own type): the same copy, element for
    /// element, at a fraction of the cost (22 Oct. 2026: the links cost twice what the components compute).
    ///
    /// <para>A dictionary with plain keys is copied the same way when its values are plain, or are themselves containers
    /// this class copies -- light by hour and by layer, a dictionary of dictionaries, was the costliest link of the step.
    /// A value of another type than the one declared sends the whole copy back to the caller.</para>
    ///
    /// <para>Anything else -- a list of lists, a container of objects -- is not flat: the callers keep their own
    /// element-by-element copy for it.</para>
    /// </summary>
    public static class FlatCopy
    {
        private static readonly ConcurrentDictionary<Type, Func<object, object>> _copiers = new();

        /// <summary>A copy of <paramref name="value"/> of its own type, when it is a flat list or array.</summary>
        public static bool TryCopy(object value, out object copy)
        {
            copy = null;
            if (value == null) return false;
            var copier = _copiers.GetOrAdd(value.GetType(), Copier);
            if (copier == null) return false;
            copy = copier(value);
            return copy != null;
        }

        private static Func<object, object> Copier(Type type)
        {
            if (type.IsArray && type.GetArrayRank() == 1 && Flat(type.GetElementType()))
                return value => ((Array)value).Clone();
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>) && Flat(type.GetGenericArguments()[0]))
                return (Func<object, object>)typeof(FlatCopy).GetMethod(nameof(ListCopier), BindingFlags.NonPublic | BindingFlags.Static)
                    .MakeGenericMethod(type.GetGenericArguments()[0]).Invoke(null, null);
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Dictionary<,>) && Flat(type.GetGenericArguments()[0]))
            {
                var key = type.GetGenericArguments()[0];
                var element = type.GetGenericArguments()[1];
                if (Flat(element))
                    return (Func<object, object>)typeof(FlatCopy).GetMethod(nameof(FlatDictionaryCopier), BindingFlags.NonPublic | BindingFlags.Static)
                        .MakeGenericMethod(key, element).Invoke(null, null);
                var inner = _copiers.GetOrAdd(element, Copier);
                if (inner != null)
                    return (Func<object, object>)typeof(FlatCopy).GetMethod(nameof(DeepDictionaryCopier), BindingFlags.NonPublic | BindingFlags.Static)
                        .MakeGenericMethod(key, element).Invoke(null, new object[] { inner });
            }
            return null;
        }

        private static Func<object, object> ListCopier<T>() => value => new List<T>((List<T>)value);

        private static Func<object, object> FlatDictionaryCopier<TKey, TValue>() =>
            value => new Dictionary<TKey, TValue>((Dictionary<TKey, TValue>)value);

        /// <summary>Each value copied by its own copier, in the order the dictionary enumerates them; null when one cannot be.</summary>
        private static Func<object, object> DeepDictionaryCopier<TKey, TValue>(Func<object, object> inner) where TValue : class =>
            value =>
            {
                var source = (Dictionary<TKey, TValue>)value;
                var copy = new Dictionary<TKey, TValue>(source.Count);
                foreach (var (key, element) in source)
                {
                    if (element == null) { copy[key] = null; continue; }
                    if (element.GetType() != typeof(TValue)) return null;
                    var copied = inner(element);
                    if (copied == null) return null;
                    copy[key] = (TValue)copied;
                }
                return copy;
            };

        /// <summary>An element type whose values are copied by value or are immutable.</summary>
        private static bool Flat(Type element) =>
            element.IsPrimitive || element.IsEnum || element == typeof(string) || element == typeof(decimal)
            || element == typeof(DateTime) || element == typeof(TimeSpan);
    }
}
