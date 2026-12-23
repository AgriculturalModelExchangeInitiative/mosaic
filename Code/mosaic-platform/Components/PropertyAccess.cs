using System;
using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Reflection;

namespace Mosaic.Components
{
    /// <summary>
    /// A property's get and set compiled once, then called as delegates. The executor read and wrote every variable of
    /// every component through <see cref="PropertyInfo.GetValue(object)"/> and <see cref="PropertyInfo.SetValue(object, object)"/>
    /// each step: the same values, at a fraction of the cost (22 Oct. 2026). A property the compiled form cannot take — no
    /// public accessor, a value-type holder — keeps reflection.
    /// </summary>
    internal static class PropertyAccess
    {
        private static readonly ConcurrentDictionary<PropertyInfo, Func<object, object>> Getters = new();
        private static readonly ConcurrentDictionary<PropertyInfo, Action<object, object>> Setters = new();

        public static object Get(PropertyInfo property, object holder) =>
            Getters.GetOrAdd(property, Getter)(holder);

        public static void Set(PropertyInfo property, object holder, object value) =>
            Setters.GetOrAdd(property, Setter)(holder, value);

        private static Func<object, object> Getter(PropertyInfo property)
        {
            var get = property.GetGetMethod();
            if (get == null || property.DeclaringType == null || property.DeclaringType.IsValueType
                || property.GetIndexParameters().Length > 0)
                return property.GetValue;
            var holder = Expression.Parameter(typeof(object));
            var body = Expression.Convert(Expression.Property(Expression.Convert(holder, property.DeclaringType), property), typeof(object));
            return Expression.Lambda<Func<object, object>>(body, holder).Compile();
        }

        private static Action<object, object> Setter(PropertyInfo property)
        {
            var set = property.GetSetMethod();
            if (set == null || property.DeclaringType == null || property.DeclaringType.IsValueType
                || property.GetIndexParameters().Length > 0)
                return property.SetValue;
            var holder = Expression.Parameter(typeof(object));
            var value = Expression.Parameter(typeof(object));
            // the same conversions SetValue makes: unboxing to the property's type, a null to a reference type
            var body = Expression.Assign(Expression.Property(Expression.Convert(holder, property.DeclaringType), property),
                                         Expression.Convert(value, property.PropertyType));
            var compiled = Expression.Lambda<Action<object, object>>(body, holder, value).Compile();
            // a null on a value type: reflection sets the type's default, as it always did
            return property.PropertyType.IsValueType
                ? (h, v) => { if (v == null) property.SetValue(h, v); else compiled(h, v); }
                : compiled;
        }
    }
}
