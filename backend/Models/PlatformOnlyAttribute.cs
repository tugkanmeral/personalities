namespace Personalities.Api.Models;

/// <summary>
/// The property is only sent to callers with system:llm-config (see PlatformFields). Never use it on a type that is
/// bound from a request body: the property would be ignored there.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class PlatformOnlyAttribute : Attribute;
