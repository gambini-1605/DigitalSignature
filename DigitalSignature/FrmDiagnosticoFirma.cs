using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Windows.Forms;
using iTextSharp.text.pdf;
using iTextSharp.text.pdf.security;
using NLog;

namespace DigitalSignature
{
    /// <summary>
    /// Herramienta de diagnóstico de la firma: muestra los certificados y su proveedor, prueba el PIN
    /// del token, firma un PDF de prueba (token o archivo PFX) y verifica la firma de un PDF.
    /// No usa la API ni la base de datos y nunca sobrescribe el PDF de entrada.
    /// </summary>
    public class FrmDiagnosticoFirma : Form
    {
        private static readonly Logger logger = LogManager.GetCurrentClassLogger();

        private class CertificadoDiagnostico
        {
            public X509Certificate2 Certificado;
            public string Proveedor;
            public bool EsToken;
            public string Estado;
        }

        private readonly FrmDigitalSignature _principal;
        private readonly StringBuilder _informe = new StringBuilder();

        private ListView lvwCertificados;
        private Button btnActualizarLista;
        private Button btnProbarPin;
        private RadioButton rbToken;
        private RadioButton rbPfx;
        private TextBox txtPdfEntrada;
        private TextBox txtPdfSalida;
        private Button btnPdfEntrada;
        private Button btnPdfSalida;
        private Button btnFirmarPrueba;
        private TextBox txtPdfVerificar;
        private Button btnPdfVerificar;
        private Button btnVerificar;
        private TextBox txtResultado;
        private Button btnCopiarInforme;
        private Button btnCerrar;

        public FrmDiagnosticoFirma(FrmDigitalSignature principal)
        {
            _principal = principal;
            ConstruirControles();
            Load += delegate { CargarCertificados(); };
        }

        #region Construcción de la ventana
        private void ConstruirControles()
        {
            Text = FrmDigitalSignature.TituloApp + " - Diagnóstico de firma";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = true;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(940, 720);
            MinimumSize = new Size(760, 640);
            Font = new Font("Segoe UI", 9f);

            // 1. Certificados y proveedor
            var grp1 = Grupo("1. Certificados con clave privada y su proveedor", 12, 10, 916, 200,
                AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right);

            lvwCertificados = new ListView
            {
                Left = 12, Top = 24, Width = 892, Height = 134,
                View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom
            };
            lvwCertificados.Columns.Add("Se usa para firmar", 130);
            lvwCertificados.Columns.Add("Proveedor de la clave", 260);
            lvwCertificados.Columns.Add("Estado", 120);
            lvwCertificados.Columns.Add("Vence", 80);
            lvwCertificados.Columns.Add("Titular", 280);
            lvwCertificados.SelectedIndexChanged += delegate { ActualizarBotones(); };

            btnActualizarLista = new Button
            {
                Left = 12, Top = 164, Width = 140, Height = 26, Text = "Actualizar lista",
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left
            };
            btnActualizarLista.Click += delegate { CargarCertificados(); };

            var lblAyuda1 = new Label
            {
                Left = 160, Top = 169, Width = 744, Height = 20, ForeColor = SystemColors.GrayText,
                Text = "Solo los certificados cuyo proveedor es un token o tarjeta se usan para firmar con token.",
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
            };

            grp1.Controls.Add(lvwCertificados);
            grp1.Controls.Add(btnActualizarLista);
            grp1.Controls.Add(lblAyuda1);

            // 2. Prueba de PIN
            var grp2 = Grupo("2. Prueba del PIN del token", 12, 216, 916, 62,
                AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right);

            btnProbarPin = new Button { Left = 12, Top = 24, Width = 140, Height = 26, Text = "Probar PIN" };
            btnProbarPin.Click += delegate { ProbarPin(); };

            var lblAyuda2 = new Label
            {
                Left = 160, Top = 29, Width = 744, Height = 20, ForeColor = SystemColors.GrayText,
                Text = "Firma un dato de prueba con el certificado elegido; Windows pedirá el PIN. No se firma ningún documento.",
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };

            grp2.Controls.Add(btnProbarPin);
            grp2.Controls.Add(lblAyuda2);

            // 3. Firma de un PDF de prueba
            var grp3 = Grupo("3. Firmar un PDF de prueba (no modifica el original)", 12, 284, 916, 142,
                AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right);

            rbToken = new RadioButton { Left = 12, Top = 22, Width = 280, Text = "Con el certificado del token elegido", Checked = true };
            rbPfx = new RadioButton { Left = 300, Top = 22, Width = 300, Text = "Con un archivo de certificado (PFX)" };

            grp3.Controls.Add(rbToken);
            grp3.Controls.Add(rbPfx);

            grp3.Controls.Add(new Label { Left = 12, Top = 52, Width = 100, Text = "PDF de entrada:" });
            txtPdfEntrada = new TextBox { Left = 118, Top = 49, Width = 680, ReadOnly = true, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            btnPdfEntrada = new Button { Left = 806, Top = 47, Width = 98, Height = 26, Text = "Examinar...", Anchor = AnchorStyles.Top | AnchorStyles.Right };
            btnPdfEntrada.Click += delegate { ElegirPdfEntrada(); };

            grp3.Controls.Add(new Label { Left = 12, Top = 82, Width = 100, Text = "PDF firmado:" });
            txtPdfSalida = new TextBox { Left = 118, Top = 79, Width = 680, ReadOnly = true, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            btnPdfSalida = new Button { Left = 806, Top = 77, Width = 98, Height = 26, Text = "Guardar en...", Anchor = AnchorStyles.Top | AnchorStyles.Right };
            btnPdfSalida.Click += delegate { ElegirPdfSalida(); };

            btnFirmarPrueba = new Button { Left = 12, Top = 108, Width = 160, Height = 26, Text = "Firmar PDF de prueba" };
            btnFirmarPrueba.Click += delegate { FirmarPdfDePrueba(); };

            grp3.Controls.Add(txtPdfEntrada);
            grp3.Controls.Add(btnPdfEntrada);
            grp3.Controls.Add(txtPdfSalida);
            grp3.Controls.Add(btnPdfSalida);
            grp3.Controls.Add(btnFirmarPrueba);

            // 4. Verificar firma
            var grp4 = Grupo("4. Verificar la firma de un PDF", 12, 432, 916, 78,
                AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right);

            grp4.Controls.Add(new Label { Left = 12, Top = 28, Width = 100, Text = "PDF a verificar:" });
            txtPdfVerificar = new TextBox { Left = 118, Top = 25, Width = 680, ReadOnly = true, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            btnPdfVerificar = new Button { Left = 806, Top = 23, Width = 98, Height = 26, Text = "Examinar...", Anchor = AnchorStyles.Top | AnchorStyles.Right };
            btnPdfVerificar.Click += delegate { ElegirPdfVerificar(); };
            btnVerificar = new Button { Left = 12, Top = 50, Width = 160, Height = 24, Text = "Verificar firma" };
            btnVerificar.Click += delegate { VerificarFirma(); };

            grp4.Controls.Add(txtPdfVerificar);
            grp4.Controls.Add(btnPdfVerificar);
            grp4.Controls.Add(btnVerificar);

            // Resultado
            var grpR = Grupo("Resultado", 12, 516, 916, 154,
                AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right);

            txtResultado = new TextBox
            {
                Left = 12, Top = 22, Width = 892, Height = 122,
                Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
                Font = new Font("Consolas", 9f), BackColor = Color.FromArgb(245, 245, 245),
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
            };
            grpR.Controls.Add(txtResultado);

            btnCopiarInforme = new Button
            {
                Left = 12, Top = 680, Width = 220, Height = 28, Text = "Copiar informe (sin datos personales)",
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left
            };
            btnCopiarInforme.Click += delegate { CopiarInforme(); };

            btnCerrar = new Button
            {
                Left = 828, Top = 680, Width = 100, Height = 28, Text = "Cerrar",
                DialogResult = DialogResult.Cancel,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Right
            };
            CancelButton = btnCerrar;

            Controls.Add(grp1);
            Controls.Add(grp2);
            Controls.Add(grp3);
            Controls.Add(grp4);
            Controls.Add(grpR);
            Controls.Add(btnCopiarInforme);
            Controls.Add(btnCerrar);

            ActualizarBotones();
        }

        private static GroupBox Grupo(string titulo, int left, int top, int width, int height, AnchorStyles anclaje)
        {
            return new GroupBox { Text = titulo, Left = left, Top = top, Width = width, Height = height, Anchor = anclaje };
        }
        #endregion

        #region Registro en pantalla y en el informe
        /// <summary>Línea que se muestra y también va al informe (sin datos personales).</summary>
        private void Linea(string texto)
        {
            txtResultado.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + texto + Environment.NewLine);
            _informe.AppendLine(DateTime.Now.ToString("HH:mm:ss") + "  " + texto);
        }

        /// <summary>Línea que solo se muestra en pantalla (puede contener datos del titular).</summary>
        private void LineaSoloPantalla(string texto)
        {
            txtResultado.AppendText("          " + texto + Environment.NewLine);
        }
        #endregion

        #region 1. Certificados
        private void CargarCertificados()
        {
            lvwCertificados.Items.Clear();

            try
            {
                int conClave = 0;
                int tokens = 0;

                using (X509Store store = new X509Store(StoreName.My, StoreLocation.CurrentUser))
                {
                    store.Open(OpenFlags.ReadOnly);

                    foreach (X509Certificate2 c in store.Certificates)
                    {
                        string proveedor = CertificadosFirma.ObtenerProveedorClave(c);
                        if (proveedor == null)
                            continue;

                        conClave++;

                        var item = new CertificadoDiagnostico
                        {
                            Certificado = c,
                            Proveedor = proveedor,
                            EsToken = CertificadosFirma.EsProveedorDeToken(proveedor),
                            Estado = CertificadosFirma.EstadoVigencia(c.NotBefore, c.NotAfter)
                        };

                        if (!CertificadosFirma.PermiteFirma(c))
                            item.Estado = item.Estado + " (sin uso de firma)";

                        if (item.EsToken)
                            tokens++;

                        var fila = new ListViewItem(item.EsToken ? "Sí (token)" : "No (software)");
                        fila.SubItems.Add(proveedor);
                        fila.SubItems.Add(item.Estado);
                        fila.SubItems.Add(c.NotAfter.ToString("dd/MM/yyyy"));
                        fila.SubItems.Add(c.GetNameInfo(X509NameType.SimpleName, false));
                        fila.Tag = item;

                        if (!item.EsToken)
                            fila.ForeColor = SystemColors.GrayText;
                        else if (item.Estado != CertificadosFirma.EstadoVigente)
                            fila.ForeColor = Color.Firebrick;

                        lvwCertificados.Items.Add(fila);
                    }
                }

                Linea("Certificados con clave en el almacén del usuario: " + conClave + "; del token: " + tokens + ".");

                foreach (ListViewItem fila in lvwCertificados.Items)
                {
                    var d = (CertificadoDiagnostico)fila.Tag;
                    Linea("  Proveedor: " + d.Proveedor + "; " + (d.EsToken ? "token" : "software") + "; estado: " + d.Estado + ".");
                }

                if (tokens == 0)
                    Linea("No hay certificados de token. Conecte el token y verifique que su software (CryptoIDE) esté instalado.");

                // Se elige por defecto el primer certificado de token
                foreach (ListViewItem fila in lvwCertificados.Items)
                {
                    if (((CertificadoDiagnostico)fila.Tag).EsToken)
                    {
                        fila.Selected = true;
                        break;
                    }
                }

                logger.Info("Diagnóstico: certificados con clave " + conClave + ", del token " + tokens + ".");
            }
            catch (Exception ex)
            {
                Linea("No se pudo leer el almacén de certificados: " + ex.GetType().Name + ".");
                logger.Error(ex, "Diagnóstico: error al leer el almacén de certificados.");
            }

            ActualizarBotones();
        }

        private CertificadoDiagnostico CertificadoElegido()
        {
            if (lvwCertificados.SelectedItems.Count != 1)
                return null;

            return (CertificadoDiagnostico)lvwCertificados.SelectedItems[0].Tag;
        }

        private void ActualizarBotones()
        {
            CertificadoDiagnostico elegido = CertificadoElegido();
            btnProbarPin.Enabled = elegido != null && elegido.EsToken;
        }
        #endregion

        #region 2. Prueba de PIN
        private void ProbarPin()
        {
            CertificadoDiagnostico elegido = CertificadoElegido();
            if (elegido == null || !elegido.EsToken)
            {
                MessageBox.Show("Elija un certificado del token en la lista.", FrmDigitalSignature.TituloApp,
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (!ConfirmarCertificadoNoVigente(elegido))
                return;

            DialogResult continuar = MessageBox.Show(
                "Windows solicitará el PIN del token.\n\n" +
                "Atención: cada PIN incorrecto reduce los intentos restantes del token y demasiados intentos fallidos lo bloquean.\n\n" +
                "¿Desea continuar?",
                FrmDigitalSignature.TituloApp, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);

            if (continuar != DialogResult.Yes)
            {
                Linea("Prueba de PIN cancelada por el usuario.");
                return;
            }

            var cronometro = Stopwatch.StartNew();
            try
            {
                Cursor = Cursors.WaitCursor;
                CertificadosFirma.ProbarAccesoAClave(elegido.Certificado);
                cronometro.Stop();

                Linea("PIN: acceso a la clave correcto en " + cronometro.ElapsedMilliseconds + " ms (incluye el tiempo de escribir el PIN). Proveedor: " + elegido.Proveedor + ".");
                logger.Info("Diagnóstico: prueba de PIN correcta en " + cronometro.ElapsedMilliseconds + " ms.");
            }
            catch (CryptographicException ex)
            {
                cronometro.Stop();
                Linea("PIN: no se pudo acceder a la clave tras " + cronometro.ElapsedMilliseconds + " ms (PIN cancelado o incorrecto, o token desconectado).");
                logger.Warn(ex, "Diagnóstico: prueba de PIN fallida tras " + cronometro.ElapsedMilliseconds + " ms.");
            }
            catch (Exception ex)
            {
                cronometro.Stop();
                Linea("PIN: error inesperado (" + ex.GetType().Name + ").");
                logger.Error(ex, "Diagnóstico: error inesperado en la prueba de PIN.");
            }
            finally
            {
                Cursor = Cursors.Default;
            }
        }

        /// <summary>Si el certificado no está vigente, pide confirmación (por defecto, No).</summary>
        private bool ConfirmarCertificadoNoVigente(CertificadoDiagnostico elegido)
        {
            if (elegido.Estado == CertificadosFirma.EstadoVigente)
                return true;

            DialogResult r = MessageBox.Show(
                "El certificado seleccionado está en estado: " + elegido.Estado + ".\n" +
                "Vigencia: del " + elegido.Certificado.NotBefore.ToString("dd/MM/yyyy") + " al " + elegido.Certificado.NotAfter.ToString("dd/MM/yyyy") + ".\n\n" +
                "Una firma hecha con un certificado no vigente puede no ser válida al verificarla.\n\n" +
                "¿Desea continuar de todos modos?",
                FrmDigitalSignature.TituloApp, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);

            if (r != DialogResult.Yes)
                Linea("El usuario no aceptó continuar con un certificado " + elegido.Estado + ".");

            return r == DialogResult.Yes;
        }
        #endregion

        #region 3. Firma de un PDF de prueba
        private void ElegirPdfEntrada()
        {
            using (var dlg = new OpenFileDialog())
            {
                dlg.Title = "PDF de entrada";
                dlg.Filter = "Archivos PDF (*.pdf)|*.pdf";
                if (dlg.ShowDialog(this) != DialogResult.OK)
                    return;

                txtPdfEntrada.Text = dlg.FileName;

                // Se propone un nombre distinto en la misma carpeta; el usuario puede cambiarlo
                txtPdfSalida.Text = Path.Combine(
                    Path.GetDirectoryName(dlg.FileName),
                    Path.GetFileNameWithoutExtension(dlg.FileName) + "-prueba.pdf");
            }
        }

        private void ElegirPdfSalida()
        {
            using (var dlg = new SaveFileDialog())
            {
                dlg.Title = "Guardar el PDF firmado de prueba";
                dlg.Filter = "Archivos PDF (*.pdf)|*.pdf";
                dlg.OverwritePrompt = true;

                if (!string.IsNullOrEmpty(txtPdfSalida.Text))
                {
                    dlg.InitialDirectory = Path.GetDirectoryName(txtPdfSalida.Text);
                    dlg.FileName = Path.GetFileName(txtPdfSalida.Text);
                }

                if (dlg.ShowDialog(this) == DialogResult.OK)
                    txtPdfSalida.Text = dlg.FileName;
            }
        }

        private void FirmarPdfDePrueba()
        {
            string entrada = txtPdfEntrada.Text;
            string salida = txtPdfSalida.Text;

            if (string.IsNullOrWhiteSpace(entrada) || !File.Exists(entrada))
            {
                MessageBox.Show("Elija el PDF de entrada.", FrmDigitalSignature.TituloApp, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (string.IsNullOrWhiteSpace(salida))
            {
                MessageBox.Show("Elija dónde guardar el PDF firmado.", FrmDigitalSignature.TituloApp, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            // El original nunca se sobrescribe
            if (string.Equals(Path.GetFullPath(entrada), Path.GetFullPath(salida), StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show("El PDF firmado debe tener un nombre o una carpeta distinta del PDF de entrada.",
                    FrmDigitalSignature.TituloApp, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            bool usarToken = rbToken.Checked;
            var cronometro = new Stopwatch();

            try
            {
                string resultado = null;
                string modo;

                if (usarToken)
                {
                    modo = "token";
                    CertificadoDiagnostico elegido = CertificadoElegido();

                    if (elegido == null || !elegido.EsToken)
                    {
                        MessageBox.Show("Elija un certificado del token en la lista.", FrmDigitalSignature.TituloApp,
                            MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }

                    if (!ConfirmarCertificadoNoVigente(elegido))
                        return;

                    Linea("Firma de prueba (token): entrada " + FrmDigitalSignature.DescribirArchivo(entrada) + ".");

                    Cursor = Cursors.WaitCursor;
                    cronometro.Start();
                    resultado = _principal.FirmaTokenUSB(entrada, salida, elegido.Certificado);
                    cronometro.Stop();
                }
                else
                {
                    modo = "archivo PFX";

                    using (var frmUpload = new FrmUploadFiles())
                    {
                        if (frmUpload.ShowDialog(this) != DialogResult.OK)
                        {
                            Linea("Firma de prueba (archivo PFX) cancelada por el usuario.");
                            return;
                        }

                        if (!_principal.ConfirmarVigenciaCertificadoArchivo(frmUpload.Certificado, frmUpload.Password))
                        {
                            Linea("El usuario no aceptó firmar con ese certificado.");
                            return;
                        }

                        Linea("Firma de prueba (archivo PFX): entrada " + FrmDigitalSignature.DescribirArchivo(entrada) + ".");

                        Cursor = Cursors.WaitCursor;
                        cronometro.Start();
                        resultado = _principal.GenerarFirmaDigitalConCertificadoYContrasenia(entrada, salida, frmUpload.Certificado, frmUpload.Password);
                        cronometro.Stop();
                    }
                }

                if (string.IsNullOrEmpty(resultado))
                {
                    Linea("La firma de prueba (" + modo + ") no se completó: no se encontró la clave privada del certificado.");
                    logger.Warn("Diagnóstico: firma de prueba (" + modo + ") sin resultado.");
                    return;
                }

                Linea("Firma de prueba (" + modo + ") correcta en " + cronometro.ElapsedMilliseconds + " ms: salida " + FrmDigitalSignature.DescribirArchivo(salida) + ".");
                LineaSoloPantalla("Guardado en: " + salida);
                logger.Info("Diagnóstico: firma de prueba (" + modo + ") correcta en " + cronometro.ElapsedMilliseconds + " ms; entrada " +
                            FrmDigitalSignature.DescribirArchivo(entrada) + "; salida " + FrmDigitalSignature.DescribirArchivo(salida) + ".");

                txtPdfVerificar.Text = salida;
            }
            catch (Exception ex)
            {
                cronometro.Stop();
                Linea("La firma de prueba falló: " + ex.GetType().Name + ".");
                LineaSoloPantalla("Detalle: " + ex.Message);
                logger.Error(ex, "Diagnóstico: error en la firma de prueba.");
            }
            finally
            {
                Cursor = Cursors.Default;
            }
        }
        #endregion

        #region 4. Verificar firma
        private void ElegirPdfVerificar()
        {
            using (var dlg = new OpenFileDialog())
            {
                dlg.Title = "PDF a verificar";
                dlg.Filter = "Archivos PDF (*.pdf)|*.pdf";
                if (dlg.ShowDialog(this) == DialogResult.OK)
                    txtPdfVerificar.Text = dlg.FileName;
            }
        }

        private void VerificarFirma()
        {
            string ruta = txtPdfVerificar.Text;

            if (string.IsNullOrWhiteSpace(ruta) || !File.Exists(ruta))
            {
                MessageBox.Show("Elija el PDF a verificar.", FrmDigitalSignature.TituloApp, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            try
            {
                Cursor = Cursors.WaitCursor;

                using (PdfReader lector = new PdfReader(ruta))
                {
                    AcroFields campos = lector.AcroFields;
                    List<string> nombres = campos.GetSignatureNames();

                    if (nombres.Count == 0)
                    {
                        Linea("Verificación: el PDF no contiene firmas digitales.");
                        return;
                    }

                    Linea("Verificación: el PDF contiene " + nombres.Count + " firma(s).");

                    int numero = 0;
                    foreach (string nombre in nombres)
                    {
                        numero++;
                        PdfPKCS7 pkcs7 = campos.VerifySignature(nombre);
                        bool integra = pkcs7.Verify();
                        bool cubreTodo = campos.SignatureCoversWholeDocument(nombre);

                        Linea("  Firma " + numero + ": integridad " + (integra ? "CORRECTA" : "ALTERADA") +
                              "; cubre todo el documento: " + (cubreTodo ? "sí" : "no") +
                              "; fecha de firma " + pkcs7.SignDate.ToString("dd/MM/yyyy HH:mm:ss") +
                              "; algoritmo " + pkcs7.GetHashAlgorithm() + ".");

                        string titular = CertificateInfo.GetSubjectFields(pkcs7.SigningCertificate).GetField("CN");
                        LineaSoloPantalla("Firma " + numero + " - titular: " + titular);

                        logger.Info("Diagnóstico: verificación firma " + numero + " de " + nombres.Count + ": integridad " + (integra ? "correcta" : "alterada") +
                                    "; cubre todo el documento " + cubreTodo + ".");
                    }

                    Linea("Nota: se verifica la integridad de la firma; no se valida la cadena de confianza ni la vigencia del certificado.");
                }
            }
            catch (Exception ex)
            {
                Linea("No se pudo verificar el PDF: " + ex.GetType().Name + ".");
                logger.Error(ex, "Diagnóstico: error al verificar la firma.");
            }
            finally
            {
                Cursor = Cursors.Default;
            }
        }
        #endregion

        #region Informe
        private void CopiarInforme()
        {
            var sb = new StringBuilder();
            sb.AppendLine(FrmDigitalSignature.TituloApp + " - informe de diagnóstico de firma");
            sb.AppendLine("Fecha: " + DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss"));
            sb.AppendLine("Sistema operativo: " + Environment.OSVersion);
            sb.AppendLine("Aplicación: versión " + typeof(FrmDigitalSignature).Assembly.GetName().Version);
            sb.AppendLine();
            sb.Append(_informe.ToString());

            try
            {
                Clipboard.SetText(sb.ToString());
                MessageBox.Show("El informe se copió al portapapeles. No incluye nombres, documentos de identidad ni rutas.",
                    FrmDigitalSignature.TituloApp, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Diagnóstico: no se pudo copiar el informe al portapapeles.");
                MessageBox.Show("No se pudo copiar al portapapeles. Intente nuevamente.",
                    FrmDigitalSignature.TituloApp, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
        #endregion
    }
}
