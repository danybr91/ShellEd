using Microsoft.Win32;
using System;
using System.Linq;
using System.Threading;
using static ShellEd.Probe.Program;

namespace ShellEd.Probe
{
    /// <summary>Entradas que salen solo en los archivos de una extensión.</summary>
    internal static class ScopeChecks
    {
        private static readonly CopyDestination Files = new("Todos los archivos", false, MenuEditorMode.File);
        private static readonly CopyDestination Json = new("Archivos .json", false, MenuEditorMode.File, false, ".json");
        private static readonly CopyDestination Desktop = new("Solo el Escritorio", false, MenuEditorMode.Background, true);

        public static void Run()
        {
            using var registry = new TestRegistry();
            using var folder = new TestFolder();
            var context = new ModernServiceChecks.Context(folder.Path);
            context.Service.InstallCertificate(null, CancellationToken.None);
            var driver = ModernEditorChecks.CreateDriver(context);
            foreach (bool isModern in new[] { false, true }) RunNew(driver, isModern);
            foreach (bool isModern in new[] { false, true }) RunChange(driver, isModern);
            RunRegistry(driver);
            RunTags(driver);
        }

        /// <summary>Etiquetas de lo que es de varias extensiones o de otras aplicaciones.</summary>
        private static void RunTags(WindowDriver driver)
        {
            Go(driver, Json with { IsModern = true });
            var own = (OwnModernMenuEntry)driver.Find("Suelta general");
            own.Scope.Extensions = new() { ".txt", ".JSON", ".xml" };
            var several = new[] { new ModernMenuEntry("App", "Abrir", ".txt", "{1}"), new ModernMenuEntry("App", "Abrir", ".json", "{1}"),
                new ModernMenuEntry("Otra", "Ver", "*", "{2}"), new ModernMenuEntry("Otra", "Ver", ".json", "{2}") };
            ModernMenuEntry.AssignExtensions(several);
            driver.Call("FillPreview", several.Append<MenuEntry>(own));
            driver.Call("UpdatePendingChanges");
            Check("Con varias extensiones, primero la que se ve y el resto en la ayuda", own.ScopeTag == ".JSON +2" && own.ScopeTagNote == "Solo sale en los archivos .JSON, .txt, .xml");
            Check("También en las de otras aplicaciones del moderno", several[1].ScopeTag == ".json +1" && several[3].ScopeTag == null);
            own.Scope.Extensions = null;
            driver.Call("UpdatePendingChanges");

            Go(driver, Json);
            var classic = new[] { @"*\shell\a", @"AllFileSystemObjects\shell\a", @"SystemFileAssociations\.json\shell\a", @"SystemFileAssociations\text\shell\a", @"jsonfile\shell\a" }
                .Select(path => (MenuEntry)new ExternalCommandMenuEntry(new RegistryMenuEntry { Name = path }, new CommandVisibility(path, false, false, true, null))).ToList();
            driver.Call("FillPreview", classic);
            driver.Call("UpdatePendingChanges");
            Check("Y en las del clásico, según de qué tipo sean", string.Join("|", classic.Select(entry => entry.ScopeTag)) == "||.json|.json…|.json…"
                && classic[4].ScopeTagNote == "Sale en los archivos de tipo «jsonfile», como los .json");
        }

        /// <summary>Cambiar entre todos los archivos y los de la extensión que se ve.</summary>
        private static void RunChange(WindowDriver driver, bool isModern)
        {
            string type = isModern ? "Moderno: " : "Clásico: ";
            var window = driver.Window;
            CopyDestination files = Files with { IsModern = isModern }, json = Json with { IsModern = isModern };
            Go(driver, files);
            driver.AddCommand("General");
            AddMenu(driver, "MenuGeneral");
            driver.Open("MenuGeneral");
            driver.AddCommand("Dentro");
            driver.Close();
            Check(type + "en General no se ofrece", driver.Save() && !window.ShowsScope && Select(driver, "General") && !window.ShowsScope);

            Go(driver, json);
            Select(driver, "MenuGeneral");
            Check(type + "en una extensión sí, y dice cómo está", window.CanChangeScope && window.IsForAllFiles && !window.IsForExtension && window.ExtensionScopeText == "Solo archivos .json");
            string names = driver.Names();
            Check(type + "solo lleva etiqueta lo que es de la extensión", driver.Find("MenuGeneral").ScopeTag == null && driver.Find("Suelta").ScopeTag == ".json"
                && driver.Find("Suelta").ScopeTagNote == "Solo sale en los archivos .json");
            driver.Call("SetScope", ".json");
            Check(type + "la etiqueta cambia al momento", driver.Selected.ScopeTag == ".json");
            driver.Show();
            Check(type + "el cambio queda pendiente, como un paso", window.IsForExtension && window.PendingCount == 1 && driver.History.Texts.Count == 1 && driver.Names() == names
                && driver.History.Texts[0] == "Menú «MenuGeneral» limitado a los archivos .json");
            driver.Undo();
            Check(type + "se deshace y se rehace", window.PendingCount == 0 && Select(driver, "MenuGeneral") && window.IsForAllFiles && Redo(driver) && window.PendingCount == 1);
            int notices = driver.Notices.Count;
            Check(type + "se guarda sin avisos ni perder el contenido", driver.Save() && driver.Question == null && driver.Find("MenuGeneral").Children.Single().Name == "Dentro"
                && window.PendingCount == 0 && driver.Notices.Count == notices + (isModern ? 1 : 0));
            driver.Open("MenuGeneral");
            driver.Selected = driver.Find("Dentro");
            Check(type + "lo de dentro va con su menú", !window.ShowsScope && window.SelectedEntryScope == "Se aplica a: Archivos .json (como su menú)");
            driver.Rename("Dentro", "Dentro 2");
            Check(type + "y se puede seguir editando", driver.Save());
            Go(driver, files);
            Check(type + "en General ya no sale", !driver.Names().Contains("MenuGeneral") && driver.Names().Contains("General"));
            Go(driver, json);
            Check(type + "y en la extensión sigue", window.PendingCount == 0 && driver.Find("MenuGeneral").Children.Single().Name == "Dentro 2");

            Select(driver, "Suelta");
            driver.Call("SetScope", (object)null);
            driver.Rename("Suelta", "Suelta general");
            Check(type + "también al revés y con otros cambios", driver.Save() && window.IsForAllFiles);
            Go(driver, files);
            Check(type + "y sale en todos los archivos", driver.Names().Contains("Suelta general"));

            Go(driver, json);
            Select(driver, "General");
            driver.Call("SetScope", ".json");
            driver.Remove("General");
            Check(type + "quitar algo con el cambio sin guardar es un solo cambio", window.PendingCount == 1);
            driver.Undo(2);
            Check(type + "y se deshace todo", window.PendingCount == 0);

            driver.Call("CopyToOtherType", driver.Find("General"));
            driver.Show();
            Check(type + "copiar lo general al otro menú lo deja general", window.IsModernMenu != isModern && window.IsForAllFiles);
            driver.Call("DiscardPendingChanges");
            driver.Call("CopyToOtherType", Find(driver, isModern, "MenuGeneral"));
            driver.Show();
            Check(type + "y lo exclusivo, exclusivo", window.IsForExtension);
            driver.Call("DiscardPendingChanges");
            Go(driver, json);
            driver.Call("MoveEntryTo", driver.Find("General"), driver.Find("MenuGeneral"));
            Check(type + "al meter algo en un menú dice qué cambia", window.StatusText.Contains("ahora solo sale en los archivos .json"));
            driver.Call("DiscardPendingChanges");
            driver.Show();
        }

        private static MenuEntry Find(WindowDriver driver, bool isModern, string name)
        {
            Go(driver, Json with { IsModern = isModern });
            return driver.Find(name);
        }

        /// <summary>En el clásico cambia la clave de sitio, con todo lo que tenga.</summary>
        private static void RunRegistry(WindowDriver driver)
        {
            var window = driver.Window;
            const string classes = @"Software\Classes\";
            string path = classes + @"*\shell\ShellEd_prueba";
            using (var key = Registry.CurrentUser.CreateSubKey(path))
            {
                key.SetValue("ShellEdOwned", 1);
                key.SetValue("MUIVerb", "Completa");
                key.SetValue("Datos", new byte[] { 1, 2, 3 });
                key.SetValue("Varios", new[] { "a", "b" });
                key.SetValue("Variable", "%TEMP%", RegistryValueKind.ExpandString);
                key.SetValue("ExtendedSubCommandsKey", @"*\shell\ShellEd_prueba\ExtendedSubCommandsKey");
                using var child = key.CreateSubKey(@"ExtendedSubCommandsKey\Shell\uno");
                child.SetValue("", "uno");
                using var command = child.CreateSubKey("command");
                command.SetValue("", "notepad.exe");
                using var nested = key.CreateSubKey(@"ExtendedSubCommandsKey\Shell\nido\shell\hoja\command");
                nested.SetValue("", "notepad.exe");
            }
            using (var key = Registry.CurrentUser.CreateSubKey(classes + @"*\shell\Ajena\command")) key.SetValue("", "notepad.exe");
            Go(driver, Files);
            driver.Call("ReloadMenus");
            Go(driver, Json);
            driver.Open("Completa");
            driver.Remove("uno");
            driver.Close();
            driver.Save();
            string before = Dump(path);

            Select(driver, "Ajena");
            Check("Las de otras aplicaciones no se pueden cambiar", window.ShowsScope && !window.CanChangeScope && window.ScopeNote.Contains("otra aplicación"));
            Select(driver, "Completa");
            driver.Call("SetScope", ".json");
            Check("Hasta guardar no se toca el Registro", Dump(path) == before);
            // Al ordenar una entrada nueva en su sitio, ShellEd evita que sea la acción del doble clic.
            Check("Al guardar pasa entera a la extensión", driver.Save() && Registry.CurrentUser.OpenSubKey(path) == null
                && Dump(classes + @"SystemFileAssociations\.json\shell\ShellEd_prueba").Replace("NeverDefault=String;", "") == before.Replace(@"*\shell\ShellEd_prueba", @"SystemFileAssociations\.json\shell\ShellEd_prueba"));
            driver.Call("RecoverEntry", RemovedEntryStore.Load().First(entry => entry.Name == "uno"));
            driver.Show();
            Check("Lo que se quitó del menú se puede recuperar en él", window.OpenMenu?.Name == "Completa" && driver.Save() && driver.Names() == "uno");
            driver.Close();

            driver.Remove("Completa");
            driver.Save();
            driver.Call("RecoverEntry", RemovedEntryStore.Load().First(entry => entry.Name == "Completa"));
            driver.Show();
            Select(driver, "Completa");
            driver.Call("SetScope", (object)null);
            driver.Open("Completa");
            driver.Remove("uno");
            driver.Close();
            Check("Recuperar, cambiar y quitar algo de dentro a la vez", driver.Save() && Dump(path) != "" && !Dump(path).Contains("uno:") && Dump(path).Contains("nido:")
                && Registry.CurrentUser.OpenSubKey(classes + @"SystemFileAssociations\.json\shell\ShellEd_prueba") == null);
        }

        private static string Dump(string path)
        {
            using var key = Registry.CurrentUser.OpenSubKey(path);
            if (key == null) return "";
            return string.Join(";", key.GetValueNames().Order().Select(name => name + "=" + Show(key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames)) + key.GetValueKind(name)))
                + "{" + string.Join("|", key.GetSubKeyNames().Order().Select(name => name + ":" + Dump(path + "\\" + name))) + "}";
        }

        private static string Show(object value) => value is Array items ? string.Join("+", items.Cast<object>()) : value.ToString();

        private static bool Select(WindowDriver driver, string name)
        {
            driver.Selected = driver.Find(name);
            return true;
        }

        private static bool Redo(WindowDriver driver)
        {
            driver.Redo();
            return true;
        }

        /// <summary>Lo que se crea en una extensión es solo de ella, y sigue ahí al salir y volver.</summary>
        private static void RunNew(WindowDriver driver, bool isModern)
        {
            string type = isModern ? "Moderno: " : "Clásico: ";
            foreach (CopyDestination place in new[] { Json, Desktop })
            {
                Go(driver, place with { IsModern = isModern });
                driver.AddCommand("Suelta");
                string scope = "Se aplica a: " + place.Name;
                Check(type + "un comando nuevo es solo de " + place.Name, driver.Window.SelectedEntryScope == scope);
                AddMenu(driver, "Menu");
                Check(type + "y un menú también", driver.Window.SelectedEntryScope == scope && driver.Save());
                Go(driver, Files with { IsModern = isModern });
                Check(type + "no sale en otro sitio", driver.Names() == "");
                Go(driver, place with { IsModern = isModern });
                Check(type + "al volver sigue ahí y no hay nada pendiente", driver.Names() == "Suelta,Menu" && driver.Window.PendingCount == 0 && driver.Save()
                    && driver.Names() == "Suelta,Menu");
            }
        }

        private static void AddMenu(WindowDriver driver, string name)
        {
            driver.Call("AddMenu_Click", null, null);
            driver.Selected.Name = name;
            driver.Show();
        }

        private static void Go(WindowDriver driver, CopyDestination destination)
        {
            driver.Call("OpenDestination", destination);
            driver.Show();
        }
    }
}
