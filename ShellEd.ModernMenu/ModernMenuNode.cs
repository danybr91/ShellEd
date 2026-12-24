using System;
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

        /// <summary>Título del menú del que se quitó. Solo lo tienen las copias de los comandos de un submenú.</summary>
        public string Menu { get; set; }

        /// <summary>Indica si salía en el menú principal. Solo lo tienen las copias de las entradas quitadas.</summary>
        public bool? InMainMenu { get; set; }

        /// <summary>Fecha en la que se creó con ShellEd. El menú no la usa.</summary>
        public string Created { get; set; }

        [JsonIgnore]
        public bool IsMenu => Children?.Count > 0;

        public string ToJson() => JsonSerializer.Serialize(this, ModernMenuJson.Default.ModernMenuNode);

        /// <summary>
        /// Lee el contenido a mano: el lector automático obliga a .NET a compilar mucho código, y retrasaría la primera
        /// apertura del menú en cada entrada.
        /// </summary>
        public static ModernMenuNode Parse(string json)
        {
            using JsonDocument document = JsonDocument.Parse(json);
            try
            {
                ModernMenuNode node = Read(document.RootElement);
                return string.IsNullOrWhiteSpace(node.Title) ? throw new JsonException("La entrada no tiene título.") : node;
            }
            catch (InvalidOperationException error)
            {
                throw new JsonException("La entrada tiene un dato que no es del tipo esperado.", error);
            }
        }

        private static ModernMenuNode Read(JsonElement source)
        {
            var node = new ModernMenuNode();
            foreach (JsonProperty property in source.EnumerateObject())
            {
                JsonElement value = property.Value;
                if (value.ValueKind == JsonValueKind.Null) continue;
                switch (property.Name)
                {
                    case "title": node.Title = value.GetString(); break;
                    case "icon": node.Icon = value.GetString(); break;
                    case "executable": node.Executable = value.GetString(); break;
                    case "parameters": node.Parameters = value.GetString(); break;
                    case "places": node.Places = ReadTexts(value); break;
                    case "menu": node.Menu = value.GetString(); break;
                    case "created": node.Created = value.GetString(); break;
                    case "inMainMenu": node.InMainMenu = value.GetBoolean(); break;
                    case "extensions": node.Extensions = ReadTexts(value); break;
                    case "children":
                        node.Children = new List<ModernMenuNode>();
                        foreach (JsonElement child in value.EnumerateArray()) node.Children.Add(Read(child));
                        break;
                }
            }
            return node;
        }

        private static List<string> ReadTexts(JsonElement source)
        {
            var texts = new List<string>();
            foreach (JsonElement text in source.EnumerateArray()) texts.Add(text.GetString());
            return texts;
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
