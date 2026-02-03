// Polyfill types for .NET Framework 4.8 that are built-in on .NET 6+.
// Previously provided by the PolySharp NuGet package.
// This file is included via Directory.Build.props only when TargetFramework == net48.

#pragma warning disable IDE0005 // Unnecessary using directive.
using System;
using System.Runtime.CompilerServices;
#pragma warning restore IDE0005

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
