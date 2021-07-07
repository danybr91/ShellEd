
namespace ShellEd
{
    partial class Addedit
    {
        /// <summary>
        ///  Required designer variable.
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary>
        ///  Clean up any resources being used.
        /// </summary>
        /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Windows Form Designer generated code

        /// <summary>
        ///  Required method for Designer support - do not modify
        ///  the contents of this method with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
            this.label1 = new System.Windows.Forms.Label();
            this.label2 = new System.Windows.Forms.Label();
            this.label3 = new System.Windows.Forms.Label();
            this.id_textBox = new System.Windows.Forms.TextBox();
            this.nombre_textBox = new System.Windows.Forms.TextBox();
            this.cmd_textBox = new System.Windows.Forms.TextBox();
            this.label4 = new System.Windows.Forms.Label();
            this.icon_button = new System.Windows.Forms.Button();
            this.accept_button = new System.Windows.Forms.Button();
            this.cancel_button = new System.Windows.Forms.Button();
            this.openIconDialog = new System.Windows.Forms.OpenFileDialog();
            this.delete_button = new System.Windows.Forms.Button();
            this.cmd_params_textBox = new System.Windows.Forms.TextBox();
            this.label5 = new System.Windows.Forms.Label();
            this.SuspendLayout();
            // 
            // label1
            // 
            this.label1.AutoSize = true;
            this.label1.CausesValidation = false;
            this.label1.Location = new System.Drawing.Point(13, 13);
            this.label1.Name = "label1";
            this.label1.Size = new System.Drawing.Size(51, 15);
            this.label1.TabIndex = 0;
            this.label1.Text = "Nombre";
            // 
            // label2
            // 
            this.label2.AutoSize = true;
            this.label2.CausesValidation = false;
            this.label2.Location = new System.Drawing.Point(12, 125);
            this.label2.Name = "label2";
            this.label2.Size = new System.Drawing.Size(60, 15);
            this.label2.TabIndex = 1;
            this.label2.Text = "Comando";
            // 
            // label3
            // 
            this.label3.AutoSize = true;
            this.label3.CausesValidation = false;
            this.label3.Location = new System.Drawing.Point(13, 70);
            this.label3.Name = "label3";
            this.label3.Size = new System.Drawing.Size(121, 15);
            this.label3.TabIndex = 2;
            this.label3.Text = "Nombre para mostrar";
            // 
            // id_textBox
            // 
            this.id_textBox.Location = new System.Drawing.Point(13, 32);
            this.id_textBox.Name = "id_textBox";
            this.id_textBox.Size = new System.Drawing.Size(189, 23);
            this.id_textBox.TabIndex = 1;
            this.id_textBox.TextChanged += new System.EventHandler(this.onTextChanged);
            // 
            // nombre_textBox
            // 
            this.nombre_textBox.Location = new System.Drawing.Point(13, 88);
            this.nombre_textBox.Name = "nombre_textBox";
            this.nombre_textBox.Size = new System.Drawing.Size(189, 23);
            this.nombre_textBox.TabIndex = 2;
            this.nombre_textBox.TextChanged += new System.EventHandler(this.onTextChanged);
            // 
            // cmd_textBox
            // 
            this.cmd_textBox.Location = new System.Drawing.Point(12, 143);
            this.cmd_textBox.Name = "cmd_textBox";
            this.cmd_textBox.Size = new System.Drawing.Size(293, 23);
            this.cmd_textBox.TabIndex = 3;
            this.cmd_textBox.TextChanged += new System.EventHandler(this.onTextChanged);
            // 
            // label4
            // 
            this.label4.AutoSize = true;
            this.label4.CausesValidation = false;
            this.label4.Location = new System.Drawing.Point(214, 13);
            this.label4.Name = "label4";
            this.label4.Size = new System.Drawing.Size(37, 15);
            this.label4.TabIndex = 6;
            this.label4.Text = "Icono";
            // 
            // icon_button
            // 
            this.icon_button.CausesValidation = false;
            this.icon_button.Location = new System.Drawing.Point(214, 32);
            this.icon_button.Name = "icon_button";
            this.icon_button.Size = new System.Drawing.Size(92, 80);
            this.icon_button.TabIndex = 5;
            this.icon_button.TextImageRelation = System.Windows.Forms.TextImageRelation.TextAboveImage;
            this.icon_button.UseVisualStyleBackColor = true;
            this.icon_button.Click += new System.EventHandler(this.icon_button_Click);
            // 
            // accept_button
            // 
            this.accept_button.DialogResult = System.Windows.Forms.DialogResult.OK;
            this.accept_button.Enabled = false;
            this.accept_button.Location = new System.Drawing.Point(150, 240);
            this.accept_button.Name = "accept_button";
            this.accept_button.Size = new System.Drawing.Size(75, 23);
            this.accept_button.TabIndex = 6;
            this.accept_button.Text = "Añadir";
            this.accept_button.UseVisualStyleBackColor = true;
            this.accept_button.Click += new System.EventHandler(this.accept_button_Click);
            // 
            // cancel_button
            // 
            this.cancel_button.CausesValidation = false;
            this.cancel_button.DialogResult = System.Windows.Forms.DialogResult.Cancel;
            this.cancel_button.Location = new System.Drawing.Point(231, 240);
            this.cancel_button.Name = "cancel_button";
            this.cancel_button.Size = new System.Drawing.Size(75, 23);
            this.cancel_button.TabIndex = 7;
            this.cancel_button.Text = "Cancelar";
            this.cancel_button.UseVisualStyleBackColor = true;
            this.cancel_button.Click += new System.EventHandler(this.cancel_button_Click);
            // 
            // openIconDialog
            // 
            this.openIconDialog.FileName = "openIconDialog";
            this.openIconDialog.Filter = "Archivos  de iconos |*.ico;*.icl;*.exe;*.dll";
            // 
            // delete_button
            // 
            this.delete_button.DialogResult = System.Windows.Forms.DialogResult.OK;
            this.delete_button.Enabled = false;
            this.delete_button.Location = new System.Drawing.Point(13, 240);
            this.delete_button.Name = "delete_button";
            this.delete_button.Size = new System.Drawing.Size(75, 23);
            this.delete_button.TabIndex = 8;
            this.delete_button.Text = "Borrar";
            this.delete_button.UseVisualStyleBackColor = true;
            this.delete_button.Click += new System.EventHandler(this.delete_button_Click);
            // 
            // cmd_params_textBox
            // 
            this.cmd_params_textBox.Location = new System.Drawing.Point(13, 195);
            this.cmd_params_textBox.Name = "cmd_params_textBox";
            this.cmd_params_textBox.Size = new System.Drawing.Size(293, 23);
            this.cmd_params_textBox.TabIndex = 4;
            this.cmd_params_textBox.Text = "%v";
            // 
            // label5
            // 
            this.label5.AutoSize = true;
            this.label5.CausesValidation = false;
            this.label5.Location = new System.Drawing.Point(12, 177);
            this.label5.Name = "label5";
            this.label5.Size = new System.Drawing.Size(236, 15);
            this.label5.TabIndex = 9;
            this.label5.Text = "Parámetros (Especifica la carpeta con \"%v\")";
            // 
            // Addedit
            // 
            this.AcceptButton = this.accept_button;
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.CancelButton = this.cancel_button;
            this.ClientSize = new System.Drawing.Size(318, 275);
            this.Controls.Add(this.label5);
            this.Controls.Add(this.cmd_params_textBox);
            this.Controls.Add(this.delete_button);
            this.Controls.Add(this.cancel_button);
            this.Controls.Add(this.accept_button);
            this.Controls.Add(this.icon_button);
            this.Controls.Add(this.label4);
            this.Controls.Add(this.cmd_textBox);
            this.Controls.Add(this.nombre_textBox);
            this.Controls.Add(this.id_textBox);
            this.Controls.Add(this.label3);
            this.Controls.Add(this.label2);
            this.Controls.Add(this.label1);
            this.Name = "Addedit";
            this.Text = "Añadir al menú v1.0";
            this.ResumeLayout(false);
            this.PerformLayout();

        }

        #endregion

        private System.Windows.Forms.Label label1;
        private System.Windows.Forms.Label label2;
        private System.Windows.Forms.Label label3;
        private System.Windows.Forms.TextBox id_textBox;
        private System.Windows.Forms.TextBox nombre_textBox;
        private System.Windows.Forms.TextBox cmd_textBox;
        private System.Windows.Forms.Label label4;
        private System.Windows.Forms.Button icon_button;
        private System.Windows.Forms.Button accept_button;
        private System.Windows.Forms.Button cancel_button;
        private System.Windows.Forms.OpenFileDialog openIconDialog;
        private System.Windows.Forms.Button delete_button;
        private System.Windows.Forms.TextBox cmd_params_textBox;
        private System.Windows.Forms.Label label5;
    }
}

