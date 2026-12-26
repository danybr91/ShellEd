using System;
using System.Globalization;

namespace ShellEd
{
    internal enum AddedEntryState
    {
        Present,
        NoPackage,
        Damaged,
        Missing,
        Doubtful
    }

    /// <summary>Comando o menú creado con ShellEd en cualquier menú, para la lista «Añadido con ShellEd».</summary>
    internal sealed class AddedEntry
    {
        /// <summary>Distingue la entrada: su ruta del Registro o, en el menú moderno, su fecha de creación.</summary>
        public string Identity { get; init; }
        public string Name { get; init; }
        public string Content { get; init; }
        public string Place { get; init; }
        public string Extensions { get; init; }
        public DateTime? Created { get; init; }
        public bool IsModern { get; init; }

        public AddedEntryState State { get; init; }

        /// <summary>Ruta de la entrada clásica.</summary>
        public string Path { get; init; }

        /// <summary>Hueco y datos de la entrada moderna.</summary>
        public int Slot { get; init; }

        public ModernMenuNode Node { get; init; }

        public bool IsMachine { get; init; }

        public string MenuType => IsModern ? "Moderno" : "Clásico";

        public DateTime? CreatedLocal => Created?.ToLocalTime();

        public string Group => State == AddedEntryState.Doubtful ? AddedEntriesDialog.DoubtfulGroup : AddedEntriesDialog.OwnGroup;

        public string StateText => State switch
        {
            AddedEntryState.NoPackage => "Desinstalada en Windows",
            AddedEntryState.Damaged => "Datos dañados",
            AddedEntryState.Missing => "Ya no existe",
            AddedEntryState.Doubtful => "Sin la marca de ShellEd",
            _ => IsMachine ? "En el menú, para todos" : "En el menú"
        };

        internal static AddedEntry FromNode(ModernMenuNode node, int slot, AddedEntryState state) => new()
        {
            Identity = GetIdentity(node),
            IsModern = true,
            Slot = slot,
            Node = node,
            Name = node.Title,
            Content = node.Children != null ? DescribeMenu(node.Children.Count) : (node.Executable + " " + node.Parameters).Trim(),
            Place = ModernMenuScope.Describe(node),
            Extensions = node.Extensions == null ? null : string.Join(", ", node.Extensions),
            Created = ParseDate(node.Created),
            State = state
        };

        internal static AddedEntry FromDamagedSlot(int slot) => new()
        {
            Identity = "hueco " + slot,
            IsModern = true,
            Slot = slot,
            Name = $"Menú {slot:D3}",
            State = AddedEntryState.Damaged
        };

        /// <summary>Las creadas con versiones anteriores no tienen fecha: se distinguen por su contenido.</summary>
        internal static string GetIdentity(ModernMenuNode node) => "moderno " + (node.Created
            ?? string.Join("|", node.Title, node.Executable, node.Parameters, string.Join(",", node.Places ?? new()), string.Join(",", node.Extensions ?? new())));

        internal static string DescribeMenu(int count) => count == 1 ? "Menú con un elemento" : $"Menú con {count} elementos";

        internal static string FormatDate(DateTime? date) => date?.ToString("o", CultureInfo.InvariantCulture);

        internal static DateTime? ParseDate(string text) =>
            DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime date) ? date : null;
    }
}
