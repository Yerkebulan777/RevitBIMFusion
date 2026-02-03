// Polyfill types for .NET Framework 4.8 that are built-in on .NET 6+.
// Previously provided by the PolySharp NuGet package.
// This file is included via Directory.Build.props only when TargetFramework == net48.

#pragma warning disable IDE0005 // Unnecessary using directive.
using System;
using System.Runtime.CompilerServices;
#pragma warning restore IDE0005

namespace System
{
    public struct Index : IEquatable<Index>
    {
        private readonly int _value;

        public Index(int value, bool fromEnd = false)
        {
            if (value < 0) throw new ArgumentOutOfRangeException(nameof(value), "value must be a non-negative integer.");
            _value = fromEnd ? ~value : value;
        }

        private Index(int value) { _value = value; }

        public static implicit operator Index(int value) => new Index(value);

        public static Index FromStart(int value) => new Index(value, false);
        public static Index FromEnd(int value) => new Index(value, true);

        public static readonly Index Start = new Index(0);
        public static readonly Index End = new Index(~0);

        public int Value => _value;
        public bool IsFromEnd => _value < 0;

        public int GetOffset(int length)
        {
            int offset = IsFromEnd ? length + _value + 1 : _value;
            if ((uint)offset > (uint)length)
                throw new IndexOutOfRangeException("Index is out of range.");
            return offset;
        }

        public bool Equals(Index other) => _value == other._value;
        public override bool Equals(object? obj) => obj is Index other && Equals(other);
        public override int GetHashCode() => _value.GetHashCode();
        public override string ToString() => IsFromEnd ? $"^{~_value}" : _value.ToString();
    }

    public struct Range : IEquatable<Range>
    {
        public Index Start { get; }
        public Index End { get; }

        public Range(Index start, Index end)
        {
            Start = start;
            End = end;
        }

        public static Range All => new Range(Index.Start, Index.End);

        public static implicit operator Range((Index start, Index end) tuple) => new Range(tuple.start, tuple.end);

        public static Range StartTo(Index end) => new Range(Index.Start, end);
        public static Range FromStart(Index start) => new Range(start, Index.End);

        public (int offset, int length) GetOffsetAndLength(int sourceLength)
        {
            int start = Start.GetOffset(sourceLength);
            int end = End.GetOffset(sourceLength);
            int length = end - start;
            if ((uint)length > (uint)sourceLength)
                throw new IndexOutOfRangeException("Range is out of range.");
            return (start, length);
        }

        public bool Equals(Range other) => Start.Equals(other.Start) && End.Equals(other.End);
        public override bool Equals(object? obj) => obj is Range other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Start, End);
        public override string ToString() => $"{Start}..{End}";
    }
}

namespace System.Runtime.CompilerServices
{
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Parameter, AllowMultiple = false, Inherited = false)]
    public sealed class IsExternalInitAttribute : Attribute { }

    [AttributeUsage(AttributeTargets.Constructor, AllowMultiple = false, Inherited = false)]
    public sealed class RequiredMemberAttribute : Attribute { }

    [AttributeUsage(AttributeTargets.Constructor | AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
    public sealed class CompilerFeatureRequiredAttribute : Attribute
    {
        public const string ReadOnlyAttributeName = "ReadOnly";

        public string FeatureName { get; }
        public bool IsStrict { get; set; }

        public CompilerFeatureRequiredAttribute(string featureName)
        {
            FeatureName = featureName;
        }
    }
}

namespace System.Diagnostics.CodeAnalysis
{
    [AttributeUsage(AttributeTargets.Parameter | AttributeTargets.Property | AttributeTargets.ReturnValue, AllowMultiple = true, Inherited = false)]
    public sealed class NotNullWhenAttribute : Attribute
    {
        public bool ReturnValue { get; }
        public NotNullWhenAttribute(bool returnValue) { ReturnValue = returnValue; }
    }

    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
    public sealed class DoesNotReturnAttribute : Attribute { }
}
