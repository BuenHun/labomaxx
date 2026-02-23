using LaboMax.Shared.Models;

namespace LaboMax.SDK;

/// <summary>
/// Marks a method as a plugin action handler.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class ActionAttribute : Attribute
{
    /// <summary>
    /// Name of the action.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Description of the action.
    /// </summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>
    /// Risk level of the action.
    /// </summary>
    public RiskLevel Risk { get; set; } = RiskLevel.Low;

    /// <summary>
    /// Whether the action is idempotent.
    /// </summary>
    public bool Idempotent { get; set; }

    /// <summary>
    /// Timeout in milliseconds.
    /// </summary>
    public int TimeoutMs { get; set; } = 30000;

    /// <summary>
    /// Name of the rollback action, if any.
    /// </summary>
    public string? RollbackAction { get; set; }

    public ActionAttribute() { }

    public ActionAttribute(string name)
    {
        Name = name ?? throw new ArgumentNullException(nameof(name));
    }
}

/// <summary>
/// Marks a method as a trigger handler.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class TriggerAttribute : Attribute
{
    /// <summary>
    /// Name of the trigger.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Description of the trigger.
    /// </summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>
    /// Type of trigger.
    /// </summary>
    public TriggerType Type { get; set; } = TriggerType.Event;

    public TriggerAttribute(string name)
    {
        Name = name ?? throw new ArgumentNullException(nameof(name));
    }
}

/// <summary>
/// Specifies a required permission for the plugin.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
public sealed class RequirePermissionAttribute : Attribute
{
    /// <summary>
    /// Type of permission required.
    /// </summary>
    public PermissionType Type { get; }

    /// <summary>
    /// Resource the permission applies to.
    /// </summary>
    public string Resource { get; }

    /// <summary>
    /// Justification for why this permission is needed.
    /// </summary>
    public string? Justification { get; set; }

    public RequirePermissionAttribute(PermissionType type, string resource)
    {
        Type = type;
        Resource = resource ?? throw new ArgumentNullException(nameof(resource));
    }
}

/// <summary>
/// Specifies plugin metadata.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
public sealed class PluginAttribute : Attribute
{
    /// <summary>
    /// Unique plugin identifier (reverse domain notation).
    /// </summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>
    /// Display name of the plugin (alias for Name).
    /// </summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>
    /// Display name of the plugin.
    /// </summary>
    public string Name
    {
        get => DisplayName;
        set => DisplayName = value;
    }

    /// <summary>
    /// Plugin description.
    /// </summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>
    /// Plugin version.
    /// </summary>
    public string Version { get; set; } = "1.0.0";

    /// <summary>
    /// Plugin author.
    /// </summary>
    public string? Author { get; set; }

    /// <summary>
    /// Minimum core version required.
    /// </summary>
    public string? MinCoreVersion { get; set; }

    /// <summary>
    /// Plugin capabilities.
    /// </summary>
    public PluginCapability[] Capabilities { get; set; } = [];

    public PluginAttribute() { }

    public PluginAttribute(string id)
    {
        Id = id ?? throw new ArgumentNullException(nameof(id));
    }

    public PluginAttribute(string id, string displayName, string version)
    {
        Id = id ?? throw new ArgumentNullException(nameof(id));
        DisplayName = displayName ?? throw new ArgumentNullException(nameof(displayName));
        Version = version ?? throw new ArgumentNullException(nameof(version));
    }
}

/// <summary>
/// Marks a method as a plugin action handler (legacy alias for ActionAttribute).
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class PluginActionAttribute : Attribute
{
    /// <summary>
    /// Name of the action.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Description of the action.
    /// </summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>
    /// Risk level of the action.
    /// </summary>
    public RiskLevel Risk { get; set; } = RiskLevel.Low;

    /// <summary>
    /// Whether the action is idempotent.
    /// </summary>
    public bool Idempotent { get; set; }

    /// <summary>
    /// Timeout in milliseconds.
    /// </summary>
    public int TimeoutMs { get; set; } = 30000;

    public PluginActionAttribute(string name)
    {
        Name = name ?? throw new ArgumentNullException(nameof(name));
    }

    public PluginActionAttribute(string name, string description) : this(name)
    {
        Description = description;
    }

    public PluginActionAttribute(string name, string description, RiskLevel risk) : this(name, description)
    {
        Risk = risk;
    }
}

/// <summary>
/// Marks a parameter as required in action input.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter, AllowMultiple = false)]
public sealed class RequiredInputAttribute : Attribute
{
    /// <summary>
    /// Error message when the input is missing.
    /// </summary>
    public string? ErrorMessage { get; set; }
}

/// <summary>
/// Specifies validation rules for action input.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter, AllowMultiple = true)]
public sealed class InputValidationAttribute : Attribute
{
    /// <summary>
    /// Minimum length for strings or minimum value for numbers.
    /// </summary>
    public double? Min { get; set; }

    /// <summary>
    /// Maximum length for strings or maximum value for numbers.
    /// </summary>
    public double? Max { get; set; }

    /// <summary>
    /// Regex pattern for string validation.
    /// </summary>
    public string? Pattern { get; set; }

    /// <summary>
    /// Custom error message.
    /// </summary>
    public string? ErrorMessage { get; set; }
}

/// <summary>
/// Marks a configuration property.
/// </summary>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false)]
public sealed class ConfigurationAttribute : Attribute
{
    /// <summary>
    /// Configuration key name.
    /// </summary>
    public string Key { get; }

    /// <summary>
    /// Whether the configuration is required.
    /// </summary>
    public bool Required { get; set; }

    /// <summary>
    /// Default value if not configured.
    /// </summary>
    public object? DefaultValue { get; set; }

    /// <summary>
    /// Description of the configuration.
    /// </summary>
    public string? Description { get; set; }

    public ConfigurationAttribute(string key)
    {
        Key = key ?? throw new ArgumentNullException(nameof(key));
    }
}

/// <summary>
/// Marks a property as a secret that should be retrieved from secure storage.
/// </summary>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false)]
public sealed class SecretAttribute : Attribute
{
    /// <summary>
    /// Secret key name.
    /// </summary>
    public string Key { get; }

    /// <summary>
    /// Whether the secret is required.
    /// </summary>
    public bool Required { get; set; } = true;

    public SecretAttribute(string key)
    {
        Key = key ?? throw new ArgumentNullException(nameof(key));
    }
}

/// <summary>
/// Marks an action method parameter with metadata.
/// </summary>
[AttributeUsage(AttributeTargets.Parameter, AllowMultiple = false)]
public sealed class ActionParamAttribute : Attribute
{
    /// <summary>
    /// Parameter name override.
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// Description of the parameter.
    /// </summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>
    /// Whether the parameter is required.
    /// </summary>
    public bool Required { get; set; } = true;

    /// <summary>
    /// Default value for the parameter.
    /// </summary>
    public object? DefaultValue { get; set; }

    public ActionParamAttribute() { }

    public ActionParamAttribute(string description)
    {
        Description = description;
    }
}
