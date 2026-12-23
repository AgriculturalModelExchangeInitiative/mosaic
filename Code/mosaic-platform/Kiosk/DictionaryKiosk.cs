using System.Collections;
using System.Collections.Generic;

namespace Mosaic.Kiosk
{
    /// <summary>
    /// Dictionnary dynamic kiosk, shared between kiosk adapters
    /// </summary>
    public sealed class DictionaryKiosk
    {
        private readonly Dictionary<string, object> _values;

        /// <summary>
        /// What the kiosk held when the step opened. See <see cref="StartStep"/>.
        /// </summary>
        private Dictionary<string, object> _atStepStart = new();

        public DictionaryKiosk() => _values = new Dictionary<string, object>();

        private DictionaryKiosk(Dictionary<string, object> source) =>
            _values = new Dictionary<string, object>(source);

        /// <summary>
        /// Kiosk copy at the start of the step. Used by <see cref="GetFromPreviousStep{T}(VariableInfo)"/>
        /// </summary>
        public void StartStep() => _atStepStart = new Dictionary<string, object>(_values);

        /// <summary>
        /// The value as of the start of the step
        /// </summary>
        public T GetFromPreviousStep<T>(VariableInfo variable)
        {
            if (_atStepStart.TryGetValue(variable.Key, out var raw)) return As<T>(variable.Key, raw);
            return Get<T>(variable);
        }

        public void Set<T>(string key, T value) => _values[key] = value;

        public T Get<T>(string key)
        {
            if (!_values.TryGetValue(key, out var raw))
                throw new KeyNotFoundException($"Kiosk has no value for key '{key}'.");
            return As<T>(key, raw);
        }

        /// <summary>
        /// The value as the reader wants it. A number a component publishes as 0/1 (CROP2ML's INT) read as a flag, or an
        /// integer read as a real: converted, as the link between two variables of the same value would. A CROP2ML
        /// package's list of reals (DOUBLELIST) read as the table the kiosk declares (double[]): copied into one. Anything
        /// else of another type is a wiring error, said with its key.
        /// </summary>
        private static T As<T>(string key, object raw)
        {
            if (raw is T typed || raw == null) return (T)raw;
            if (raw is List<double> list && typeof(T) == typeof(double[])) return (T)(object)list.ToArray();
            if (raw is System.IConvertible && (typeof(T).IsPrimitive || typeof(T) == typeof(decimal)))
                return (T)System.Convert.ChangeType(raw, typeof(T), System.Globalization.CultureInfo.InvariantCulture);
            throw new System.InvalidCastException($"Kiosk key '{key}' holds a {raw.GetType().Name}, read as a {typeof(T).Name}.");
        }

        public bool TryGet<T>(string key, out T value)
        {
            if (_values.TryGetValue(key, out var raw) && raw is T typed) { value = typed; return true; }
            // a package's list of reals read as a table: as Get reads it
            if (raw is List<double> && typeof(T) == typeof(double[])) { value = As<T>(key, raw); return true; }
            // a flag published as 0/1, an integer read as a real: as Get reads it
            if (raw is System.IConvertible && (typeof(T).IsPrimitive || typeof(T) == typeof(decimal))) { value = As<T>(key, raw); return true; }
            value = default;
            return false;
        }

        /// <summary>Every key the kiosk currently holds. Order is not meaningful.</summary>
        public IReadOnlyCollection<string> Keys => _values.Keys;

        // ---- VariableInfo overloads (the kiosk key = the variable identity) ----
        public void Set<T>(VariableInfo variable, T value) => Set(variable.Key, value);
        public T Get<T>(VariableInfo variable) => Get<T>(variable.Key);
        public bool TryGet<T>(VariableInfo variable, out T value) => TryGet(variable.Key, out value);

        /// <summary>
        /// A copy that shares its values. Cheap, and only safe when the copy is about to be overwritten
        /// — which is the case where it is used: a probe universe clones the kiosk and then republishes
        /// everything into it.
        ///
        /// <para><b>Do not keep the result.</b> The arrays are shared with the original, and adapters
        /// hold their arrays in fields and republish the same instance every step — so a clone kept
        /// across a step silently changes underneath. <see cref="Snapshot"/> is the one to keep.</para>
        /// </summary>
        public DictionaryKiosk Clone() => new DictionaryKiosk(_values);

        /// <summary>
        /// A copy that is safe to keep for as long as you like — one step of the simulation, frozen.
        ///
        /// <para><b>Why a plain copy is not enough.</b> Most adapters hold their output arrays in a
        /// field and publish the SAME instance every step, so a dictionary copy would give every step of
        /// the season a pointer to one array holding the last step's numbers. The soil profile would
        /// look flat in time and nothing would report an error.</para>
        ///
        /// <para><b>The contract this relies on.</b> A value on the kiosk is a scalar, a string, a date,
        /// or one of the containers below (lists and dictionaries of those) — never a class. Scalars are
        /// copied by value and the containers are copied here, so nothing is aliased. An object with
        /// mutable fields does not belong on the kiosk, and if one is put there this will alias it.</para>
        /// </summary>
        public DictionaryKiosk Snapshot()
        {
            var frozen = new Dictionary<string, object>(_values.Count);
            foreach (var (key, value) in _values) frozen[key] = Freeze(value);

            return new DictionaryKiosk(frozen);
        }

        /// <summary>
        /// Copies the containers and shares everything else. Recursive, because the irradiance
        /// publishes light by hour AND by leaf layer — a dictionary of dictionaries, where copying only
        /// the outer one would leave every step pointing at the same inner rows.
        /// </summary>
        private static object Freeze(object value) => value switch
        {
            null => null,
            string _ => value,          // IEnumerable, but immutable — must not fall through
            System.Array array => FreezeArray(array),
            IDictionary dictionary => FreezeDictionary(dictionary),
            IList list => FreezeList(list),
            _ => value,                 // scalars and dates: immutable
        };

        private static object FreezeArray(System.Array array)
        {
            var copy = (System.Array)array.Clone();

            // an array OF containers needs its elements frozen too; an array of doubles does not, and
            // that is the overwhelming majority, so the element type decides rather than a blind walk
            if (array.GetType().GetElementType()?.IsValueType != false) return copy;

            for (int i = 0; i < copy.Length; i++) copy.SetValue(Freeze(copy.GetValue(i)), i);
            return copy;
        }

        private static object FreezeDictionary(IDictionary dictionary)
        {
            if (FlatCopy.TryCopy(dictionary, out var flat)) return flat;
            var copy = (IDictionary)System.Activator.CreateInstance(dictionary.GetType());
            foreach (DictionaryEntry entry in dictionary) copy[entry.Key] = Freeze(entry.Value);

            return copy;
        }

        private static object FreezeList(IList list)
        {
            // a list of plain values: the same copy, in one piece
            if (FlatCopy.TryCopy(list, out var flat)) return flat;

            var copy = (IList)System.Activator.CreateInstance(list.GetType());
            foreach (var item in list) copy.Add(Freeze(item));

            return copy;
        }
    }
}
