namespace Mosaic.Kiosk
{
    /// <summary>
    /// Identity of a value living on the kiosk (blackboard). <see cref="Key"/> is the stable
    /// dictionary key. This is the single shared vocabulary: adapters declare their Reads/Writes
    /// with <c>VariableInfo</c>, the kiosk is keyed by it, and user-facing outputs
    /// (<c>OutputVariableInfo</c>) DERIVE from it — so the kiosk keys and the output catalogue are
    /// never two standalone worlds. Two of the same key are the same variable, whatever each says of it:
    /// what a variable is (unit, description) is said by the component that writes it (<see cref="KioskDefinitions"/>).
    /// </summary>
    public record VariableInfo(string Key, string Description, string Unit = "")
    {
        public virtual bool Equals(VariableInfo other) => other is not null && Key == other.Key;

        public override int GetHashCode() => Key?.GetHashCode() ?? 0;
    }
}
