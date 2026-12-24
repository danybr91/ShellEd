using System;
using System.Collections.Generic;
using System.Linq;

namespace ShellEd
{
    /// <summary>
    /// Copia una entrada, con su contenido si es un menú, para otro sitio o para el otro tipo de menú. No toca el original
    /// ni guarda nada: solo prepara la copia y explica qué no se puede llevar.
    /// </summary>
    internal sealed class MenuEntryCopy
    {
        internal const string OneLevelMessage = "Un menú solo se puede copiar al primer nivel: los menús tienen un único nivel de submenú.";
        private static readonly HashSet<string> KnownValues = new(StringComparer.OrdinalIgnoreCase)
        {
            "", "MUIVerb", "Icon", "Extended", "SubCommands", "ExtendedSubCommandsKey", "NeverDefault",
            "ShellEdOwned", "ShellEdCreated", "ShellEdEmptyMenu", "ProgrammaticAccessOnly"
        };

        private readonly CopyDestination destination;
        private readonly List<string> excluded = new();
        private readonly List<string> notes = new();

        private MenuEntryCopy(CopyDestination destination) => this.destination = destination;

        /// <summary>Entrada nueva sin guardar, o null si no se puede copiar.</summary>
        public MenuEntry Entry { get; private set; }

        /// <summary>Motivo por el que no se puede copiar, o null.</summary>
        public string Error { get; private set; }

        /// <summary>Elementos del menú que se quedan fuera, con su motivo.</summary>
        public IReadOnlyList<string> Excluded => excluded;

        /// <summary>Lo que cambia o hay que revisar en la copia.</summary>
        public IReadOnlyList<string> Notes => notes;

        public static MenuEntryCopy Create(MenuEntry source, CopyDestination destination)
        {
            var result = new MenuEntryCopy(destination);
            result.Error = source?.CanEdit != true ? "Solo se pueden copiar entradas propias o editables."
                : source.IsMenu && destination.Menu != null ? OneLevelMessage
                : !source.IsMenu ? result.GetExclusion(source) : null;
            if (result.Error != null) return result;

            // Lo que no vale en el destino se quita antes de copiar, para poder decirlo.
            List<MenuEntry> children = source.Children.Where(child =>
            {
                string reason = result.GetExclusion(child);
                if (reason != null) result.excluded.Add("«" + child.Name + "»: " + reason);
                return reason == null;
            }).ToList();
            result.Entry = destination.IsModern ? result.CreateModern(source, children) : result.CreateClassic(source, children);
            result.AddNotes(source, children);
            return result;
        }

        private string GetExclusion(MenuEntry entry)
        {
            return destination.IsModern && !entry.IsMenu && CommandArguments.IsBatchFile(Environment.ExpandEnvironmentVariables(entry.Executable ?? string.Empty))
                ? "el menú moderno no admite archivos .bat ni .cmd." : null;
        }

        private MenuEntry CreateModern(MenuEntry source, IEnumerable<MenuEntry> children)
        {
            OwnModernMenuEntry copy = CreateModernEntry(source);
            if (destination.Menu == null)
            {
                ModernMenuScope.Assign(copy.Scope, destination.Mode, destination.IsDesktop, destination.IsForAllFiles ? null : destination.Extension);
                if (source is OwnModernMenuEntry original) copy.CopyPlacement(original);
                else copy.SetDefaultPlacement();
            }
            foreach (MenuEntry child in children) copy.Children.Add(CreateModernEntry(child));
            return copy;
        }

        private static OwnModernMenuEntry CreateModernEntry(MenuEntry source) => new()
        {
            Name = source.Name,
            Kind = source.Kind,
            Icon = source.Icon,
            Executable = source.Executable ?? string.Empty,
            Parameters = source.Parameters,
            DisplayIcon = source.DisplayIcon
        };

        private MenuEntry CreateClassic(MenuEntry source, IEnumerable<MenuEntry> children)
        {
            RegistryMenuEntry copy;
            if (source is RegistryMenuEntry original)
            {
                copy = original.Duplicate();
                if (destination.Menu != null) copy.IsExtended = destination.Menu.IsExtended;
            }
            else
            {
                copy = CreateClassicEntry(source);
                foreach (MenuEntry child in children) copy.Children.Add(CreateClassicEntry(child));
            }
            if (destination.Menu == null) copy.NewEntryScope = destination.ClassicScope;
            return copy;
        }

        private static RegistryMenuEntry CreateClassicEntry(MenuEntry source) => new()
        {
            Name = source.Name,
            Kind = source.Kind,
            Icon = source.Icon,
            Executable = source.Executable,
            Parameters = source.Parameters,
            DisplayIcon = source.DisplayIcon
        };

        private void AddNotes(MenuEntry source, IReadOnlyCollection<MenuEntry> children)
        {
            var copied = children.Prepend(source).ToList();
            var commands = copied.Where(entry => !entry.IsMenu).ToList();
            if (destination.IsModern && source is RegistryMenuEntry)
            {
                if (copied.Any(entry => entry.IsExtended)) notes.Add("El menú moderno no tiene la opción de Mayús: la copia saldrá siempre.");
                if (copied.Any(HasOtherValues)) notes.Add("Las opciones avanzadas del Registro que ShellEd no edita no se copian al menú moderno.");
                AddCommandNote(commands.Where(entry => UsesOtherMark(entry.Parameters)), "usa parámetros que el menú moderno no sustituye: solo admite %1 y %v.");
            }
            else if (!destination.IsModern && source is OwnModernMenuEntry && destination.Menu == null)
            {
                notes.Add("El menú clásico no distingue entre menú principal y extensiones: la copia saldrá siempre, también sin Mayús.");
            }

            if (MenuEntryValidator.HasReadOnlyChildren(source))
            {
                if (destination.IsModern) excluded.Add("Los elementos de este menú que ShellEd no puede editar.");
                else notes.Add("Los submenús anidados que contenga no se copian.");
            }

            if (!destination.IsModern && destination.Mode == MenuEditorMode.Background)
            {
                AddCommandNote(commands.Where(UsesItem),
                    "usa %1 o %l, que no valen en el fondo de una carpeta ni en el Escritorio. Cámbialo por %v antes de guardar.");
            }
        }

        private void AddCommandNote(IEnumerable<MenuEntry> entries, string text)
        {
            foreach (MenuEntry entry in entries) notes.Add("«" + entry.Name + "» " + text);
        }

        private static bool HasOtherValues(MenuEntry entry) =>
            entry.RegistryMetadata?.Locations.Any(location => location.Snapshot?.Values.Keys.Any(name => !KnownValues.Contains(name)) == true) == true;

        /// <summary>Indica si necesita un archivo o una carpeta elegidos.</summary>
        internal static bool UsesItem(MenuEntry entry) => UsesMark(entry.Parameters, '1') || UsesMark(entry.Parameters, 'l');

        private static bool UsesMark(string parameters, char mark)
        {
            for (int index = 0; index < (parameters?.Length ?? 0) - 1; index++)
            {
                if (parameters[index] == '%' && char.ToLowerInvariant(parameters[index + 1]) == mark) return true;
            }
            return false;
        }

        private static bool UsesOtherMark(string parameters)
        {
            // Una variable como %TEMP% no es una marca.
            string text = System.Text.RegularExpressions.Regex.Replace(parameters ?? string.Empty, "%[A-Za-z_][A-Za-z0-9_()]+%", string.Empty);
            return "*023456789dwsuih~".Any(mark => UsesMark(text, mark));
        }
    }
}
