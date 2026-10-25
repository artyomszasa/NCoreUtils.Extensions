namespace NCoreUtils.ObservableProperties;

public enum FieldChangeTriggerStrategy
{
    /// <summary>
    /// Change event is only triggered when current value is not equal to the new value according to the selected
    /// equality comparison.
    /// </summary>
    Default = 0,
    /// <summary>
    /// Change event is triggered each time value is set (not depending in old/new value equality).
    /// </summary>
    Always = 1,
    /// <summary>
    /// Change event is triggered once value is set for the first time, then each time current value is not equal to the
    /// new value accoring to the selected equality comparison.
    /// </summary>
    InitialSet = 2
}

internal class ObservableFieldTarget(
    TypeDescriptor host,
    TypeDescriptor valueType,
    string fieldName,
    EqualityComparerDescriptor? equalityComparer,
    FieldChangeTriggerStrategy strategy)
    : IEquatable<ObservableFieldTarget>
{
    public TypeDescriptor Host { get; } = host ?? throw new ArgumentNullException(nameof(host));

    public TypeDescriptor ValueType { get; } = valueType ?? throw new ArgumentNullException(nameof(valueType));

    public string FieldName { get; } = fieldName ?? throw new ArgumentNullException(nameof(fieldName));

    public EqualityComparerDescriptor? EqualityComparer { get; } = equalityComparer;

    public FieldChangeTriggerStrategy Strategy { get; } = strategy;

    #region equality

    public static bool operator== (ObservableFieldTarget? a, ObservableFieldTarget? b)
        => a is null
            ? b is null
            : a.Equals(b);

    public static bool operator!= (ObservableFieldTarget? a, ObservableFieldTarget? b)
        => !(a == b);

    public bool Equals([NotNullWhen(true)] ObservableFieldTarget? other)
        => ReferenceEquals(this, other)
            || (other is not null
                && Host.Equals(other.Host)
                && ValueType.Equals(other.ValueType)
                && StringComparer.Ordinal.Equals(FieldName, other.FieldName)
                && EqualityComparer == other.EqualityComparer
                && Strategy == other.Strategy);

    public override bool Equals([NotNullWhen(true)] object? obj)
        => Equals(obj as ObservableFieldTarget);

    public override int GetHashCode()
        => Host.GetHashCode()
            ^ ValueType.GetHashCode()
            ^ StringComparer.Ordinal.GetHashCode(FieldName);

    #endregion
}
