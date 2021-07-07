using System;
using System.Drawing;
using System.Windows.Forms;

namespace ShellEd
{
    public partial class Addedit : Form
    {
        public Addedit()
        {
            InitializeComponent();
            openIconDialog.FileName = "";
        }

        private void onTextChanged(object sender, System.EventArgs e)
        {
            accept_button.Enabled = 
                id_textBox.Text.Trim().Length > 0 &&
                nombre_textBox.Text.Trim().Length > 0 &&
                cmd_textBox.Text.Trim().Length > 0;

            //show_button.Enabled = id_textBox.Text.Trim().Length > 0;
        }
        private void icon_button_Click(object sender, System.EventArgs e)
        {
            DialogResult result = openIconDialog.ShowDialog();
            if (result == DialogResult.OK)
            {
                Icon icon = Icon.ExtractAssociatedIcon(openIconDialog.FileName);
                if (icon != null)
                {
                    icon_button.Image = icon.ToBitmap();
                }
            }
        }

        private void accept_button_Click(object sender, System.EventArgs e)
        {
            Item item = new Item {
                Key = id_textBox.Text,
                Name = nombre_textBox.Text,
                Icon = openIconDialog.FileName,
                Command = new CMD{ ExePath = cmd_textBox.Text , Params = cmd_params_textBox.Text }
            };

            try
            {
                if (Program.AddItem(item))
                {
                    MessageBox.Show("Entrada agregada.", "Info", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    DialogResult = DialogResult.OK;
                }
                else
                {
                    MessageBox.Show("Error al agregar la entrada.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }catch(Exception err)
            {
                MessageBox.Show("Error al agregar la entrada: \n" + err.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void cancel_button_Click(object sender, System.EventArgs e)
        {
            Close();
        }

        private void show_registry_button_Click(object sender, EventArgs e)
        {
            Program.OpenRegedit();
        }

        private void delete_entry(string id)
        {
            if (Program.RemoveItem(id))
            {
                MessageBox.Show("Entrada eliminada.", "Info", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
            {
                MessageBox.Show("Error al borrar la entrada o no existe entrada que borrar.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
