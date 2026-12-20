using System;
using System.Collections.Generic;
using System.Drawing;
using System.Security.Cryptography.X509Certificates;
using System.Windows.Forms;

namespace DigitalSignature
{
    /// <summary>
    /// Ventana para elegir, de forma explícita, el certificado del token con el que se firmará.
    /// </summary>
    public class FrmSeleccionCertificado : Form
    {
        private readonly List<CertificadoToken> _certificados;
        private ListView lvwCertificados;
        private Button btnAceptar;
        private Button btnCancelar;
        private Label lblInstruccion;

        /// <summary>Certificado elegido por el usuario (null si canceló).</summary>
        public CertificadoToken Seleccionado { get; private set; }

        public FrmSeleccionCertificado(List<CertificadoToken> certificados)
        {
            _certificados = certificados;
            ConstruirControles();
            CargarLista();
        }

        private void ConstruirControles()
        {
            Text = FrmDigitalSignature.TituloApp;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(760, 300);

            lblInstruccion = new Label
            {
                Left = 12,
                Top = 12,
                Width = 736,
                Height = 34,
                Text = "Se firmará con el certificado que elija. Windows solicitará el PIN del token."
            };

            lvwCertificados = new ListView
            {
                Left = 12,
                Top = 52,
                Width = 736,
                Height = 190,
                View = View.Details,
                FullRowSelect = true,
                MultiSelect = false,
                HideSelection = false
            };
            lvwCertificados.Columns.Add("Estado", 150);
            lvwCertificados.Columns.Add("Titular", 240);
            lvwCertificados.Columns.Add("Emisor", 230);
            lvwCertificados.Columns.Add("Vence", 100);
            lvwCertificados.SelectedIndexChanged += delegate { btnAceptar.Enabled = lvwCertificados.SelectedItems.Count == 1; };
            lvwCertificados.DoubleClick += delegate { Aceptar(); };

            btnAceptar = new Button
            {
                Left = 572,
                Top = 258,
                Width = 85,
                Text = "Aceptar",
                Enabled = false
            };
            btnAceptar.Click += delegate { Aceptar(); };

            btnCancelar = new Button
            {
                Left = 663,
                Top = 258,
                Width = 85,
                Text = "Cancelar",
                DialogResult = DialogResult.Cancel
            };

            AcceptButton = btnAceptar;
            CancelButton = btnCancelar;

            Controls.Add(lblInstruccion);
            Controls.Add(lvwCertificados);
            Controls.Add(btnAceptar);
            Controls.Add(btnCancelar);
        }

        private void CargarLista()
        {
            foreach (CertificadoToken item in _certificados)
            {
                X509Certificate2 c = item.Certificado;
                var fila = new ListViewItem(item.Estado);
                fila.SubItems.Add(c.GetNameInfo(X509NameType.SimpleName, false));
                fila.SubItems.Add(c.GetNameInfo(X509NameType.SimpleName, true));
                fila.SubItems.Add(c.NotAfter.ToString("dd/MM/yyyy"));
                fila.Tag = item;
                if (!item.Vigente)
                    fila.ForeColor = Color.Firebrick;
                lvwCertificados.Items.Add(fila);
            }

            if (lvwCertificados.Items.Count > 0)
                lvwCertificados.Items[0].Selected = true;
        }

        private void Aceptar()
        {
            if (lvwCertificados.SelectedItems.Count != 1)
                return;

            Seleccionado = (CertificadoToken)lvwCertificados.SelectedItems[0].Tag;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
