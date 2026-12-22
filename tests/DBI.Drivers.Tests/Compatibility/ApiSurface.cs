using System.Globalization;
using System.Reflection;

namespace DBI.Drivers.Tests.Compatibility;

internal static class ApiSurface
{
    const BindingFlags Declared = BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    public static string[] Describe(Assembly assembly)
    {
        var lines = new List<string> { "assembly " + assembly.FullName };
        foreach (var dependency in assembly.GetReferencedAssemblies().OrderBy(a => a.Name, StringComparer.Ordinal))
            lines.Add("requires " + dependency.FullName);

        foreach (var type in assembly.GetExportedTypes().OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            lines.Add($"{type.Attributes} {type.FullName} : {type.BaseType}" +
                (type.IsEnum ? " (" + type.GetEnumUnderlyingType() + ")" : "") +
                string.Concat(type.GetInterfaces().Select(t => t.ToString()).Order(StringComparer.Ordinal).Select(i => ", " + i)));
            var members = new List<string>();
            foreach (var f in type.GetFields(Declared).Where(f => f.IsPublic || f.IsFamily || f.IsFamilyOrAssembly))
                members.Add($"{f.Attributes} {f.FieldType} {f.Name}" + (f.IsLiteral ? " = " + Value(f.GetRawConstantValue()) : ""));
            // Include get/set and add/remove accessors individually to preserve their visibility and signatures.
            var methods = type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared));
            foreach (var m in methods.Where(m => m.IsPublic || m.IsFamily || m.IsFamilyOrAssembly))
            {
                string result = m is MethodInfo mi ? mi.ReturnType.ToString() : "ctor";
                string args = string.Join(", ", m.GetParameters().Select(a =>
                    $"{a.Attributes} {a.ParameterType} {a.Name}" + (a.HasDefaultValue ? " = " + Value(a.RawDefaultValue) : "")));
                string generic = m.IsGenericMethod ? "<" + string.Join(",", m.GetGenericArguments().Select(t => t.Name)) + ">" : "";
                members.Add($"{m.Attributes} {result} {m.Name}{generic}({args})");
            }
            lines.AddRange(members.Order(StringComparer.Ordinal).Select(x => "  " + x));
        }
        return lines.Select(line => line.TrimEnd()).ToArray();
    }

    static string Value(object? value) => value switch
    {
        null => "null",
        string s => System.Text.Json.JsonSerializer.Serialize(s),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture)!
    };
}
