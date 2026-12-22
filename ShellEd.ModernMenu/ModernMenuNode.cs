using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ShellEd
{
    /// <summary>Contenido de una entrada del menú moderno, tal como se guarda en su archivo JSON.</summary>
    internal sealed class ModernMenuNode
    {
        public string Title { get; set; }
        public string Icon { get; set; }
        public string Executable { get; set; }
        public string Parameters { get; set; }

        /// <summary>Sitios donde aparece (<see cref="ModernMenuPlaces"/>). Solo se usa en el primer nivel.</summary>
        public List<string> Places { get; set; }

        /// <summary>Extensiones de archivo a las que se limita, con su punto. Sin valor, todas.</summary>
        public List<string> Extensions { get; set; }

        public List<ModernMenuNode> Children { get; set; }

        [JsonIgnore]
        public bool IsMenu => Children?.Count > 0;

        public string ToJson() => JsonSerializer.Serialize(this, ModernMenuJson.Default.ModernMenuNode);

        public static ModernMenuNode Parse(string json)
        {
            ModernMenuNode node = JsonSerializer.Deserialize(json, ModernMenuJson.Default.ModernMenuNode);
            return string.IsNullOrWhiteSpace(node?.Title) ? throw new JsonException("La entrada no tiene título.") : node;
        }

        /// <summary>Lee el archivo sin impedir que ShellEd lo sustituya a la vez.</summary>
        public static ModernMenuNode Read(string path)
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return Parse(reader.ReadToEnd());
        }
    }

    internal static class ModernMenuPlaces
    {
        public const string File = "file";
        public const string Folder = "folder";
        public const string Background = "background";
        public const string Desktop = "desktop";
    }

    [JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, WriteIndented = true)]
    [JsonSerializable(typeof(ModernMenuNode))]
    internal sealed partial class ModernMenuJson : JsonSerializerContext
    {
    }
}
