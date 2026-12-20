#region using
using DigitalSignature.Models;
using iTextSharp.text.pdf;
using iTextSharp.text.pdf.security;
using Newtonsoft.Json;
using NLog;
using Org.BouncyCastle.Asn1.Cmp;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Pkcs;
using Org.BouncyCastle.Security;
using System;
using System.Collections.Generic;
using System.Configuration;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Windows.Forms.VisualStyles;

#endregion

namespace DigitalSignature
{
    public partial class FrmDigitalSignature : Form
    {
        #region Variables
        /// <summary>Nombre de la aplicación: título de las ventanas y de los mensajes.</summary>
        internal const string TituloApp = "Signature Agent - DigitalSoft";
        private static readonly Logger logger = LogManager.GetCurrentClassLogger();
        private static readonly HttpClient client = new HttpClient();
        private string ApiUrl = ConfigurationManager.AppSettings["ApiUrl"] ?? "https://localhost:7010/api/signature/status";
        private Guid _requestId;
        private List<int> _documentIds;
        private bool _cabeceraMarcada;
        private bool _actualizandoChecks;
        private bool _cancelarLote;
        private bool _firmando;
        private Button btnCancelarLote;
        private string _huellaCertificadoArchivo = "no disponible";

        private Panel pnlLoader;
        private Label lblLoader;
        private ProgressBar pbLoader;

        private static readonly HttpClient _http = new HttpClient
        {
            BaseAddress = new Uri(ConfigurationManager.AppSettings["ApiBaseUrl"]),
            Timeout = TimeSpan.FromSeconds(30)
        };
        #endregion

        #region Constructores y carga
        public FrmDigitalSignature() : this(Guid.Empty, new List<int>()) { }

        public FrmDigitalSignature(Guid requestId, List<int> documentIds)
        {
            InitializeComponent();
            ConfigurarLogger();
            CrearLoader();
            CrearCheckCabecera();
            PrepararInterfaz();

            _requestId = requestId;
            _documentIds = documentIds;
        }

        private void FrmDigitalSignature_Load(object sender, EventArgs e)
        {
            // El foco inicial queda en el mecanismo de firma elegido
            this.ActiveControl = rbArchivoPfx.Checked ? (Control)rbArchivoPfx : rbTokenUSB;

            CargarGrilla();
        }

        private void CargarGrilla()
        {
            if (_requestId != Guid.Empty && _documentIds != null && _documentIds.Count > 0)
            {
                LoadForm(_requestId, _documentIds);
            }
            else
            {
                logger.Warn("El formulario se abrió sin un RequestId o lista de documentos válidos.");
                MessageBox.Show("No se recibieron los parámetros necesarios para la consulta.", TituloApp, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private async void LoadForm(Guid requestId, List<int> documentIds)
        {
            try
            {
                MostrarLoader(true, "Consultando documentos...");
                logger.Info("Iniciando consulta de firma a la API.");

                // 1. Armar el Request
                var requestData = new SignatureApiRequest
                {
                    RequestId = requestId,
                    DocumentIds = documentIds
                };

                string jsonRequest = JsonConvert.SerializeObject(requestData);
                var content = new StringContent(jsonRequest, Encoding.UTF8, "application/json");

                logger.Info($"Enviando RequestId: {requestData.RequestId} con {requestData.DocumentIds.Count} documentos.");
                logger.Info($"ApiUrl: {ApiUrl}");

                // 2. Llamar a la API
                HttpResponseMessage response = await client.PostAsync(ApiUrl, content);

                if (response.IsSuccessStatusCode)
                {
                    string jsonResponse = await response.Content.ReadAsStringAsync();
                    var apiResponse = JsonConvert.DeserializeObject<SignatureApiResponse>(jsonResponse);

                    // 3. Llenar los controles de texto (Cabecera)
                    txtRequestId.Text = apiResponse.RequestId.ToString();
                    txtEstadoSolicitud.Text = apiResponse.Status;
                    txtFechaCreacion.Text = apiResponse.DateCreated.ToString("dd/MM/yyyy HH:mm");

                    // 4. Llenar la grilla
                    dgvDocumentos.DataSource = apiResponse.Documents;
                    dgvDocumentos.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
                    logger.Info($"Consulta exitosa. Estado: {apiResponse.Status}, Documentos recibidos: {apiResponse.Documents?.Count}");
                    Pantalla("Consulta exitosa: " + apiResponse.Documents?.Count + " documentos recibidos; estado de la solicitud " + apiResponse.Status + ".");
                }
                else
                {
                    logger.Warn($"La API devolvió un estado no exitoso: {response.StatusCode} - {response.ReasonPhrase}");
                    Pantalla("La API respondió con un error: " + response.StatusCode + ".");
                    MessageBox.Show($"Error al consultar API: {response.StatusCode} - {response.ReasonPhrase}", TituloApp, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Ocurrió un error: {ex.Message}", TituloApp, MessageBoxButtons.OK, MessageBoxIcon.Error);
                logger.Error(ex, "Ocurrió una excepción durante la llamada a la API.");
                Pantalla("No se pudo consultar la API: " + ex.Message);
            }
            finally
            {
                MostrarLoader(false);
                logger.Info("Finalizó el proceso del botón consultar.");
            }
        }

        private void ConfigurarLogger()
        {
            var config = new NLog.Config.LoggingConfiguration();

            string rutaLog = ConfigurationManager.AppSettings["RutaLogs"] ?? "${basedir}/logs/SignatureLog-${shortdate}.txt";

            var logfile = new NLog.Targets.FileTarget("logfile")
            {
                FileName = rutaLog,
                Layout = "${longdate} | ${uppercase:${level}} | ${message} ${exception:format=tostring}"
            };

            config.AddRule(LogLevel.Info, LogLevel.Fatal, logfile);
            LogManager.Configuration = config;
        }
        #endregion

        #region Interfaz
        /// <summary>Agrega una línea con hora al panel «Log del proceso» (solo mensajes para el usuario: sin rutas ni datos del firmante).</summary>
        private void Pantalla(string mensaje)
        {
            if (IsDisposed || txtLogProceso == null) return;

            if (txtLogProceso.InvokeRequired)
            {
                txtLogProceso.BeginInvoke(new Action<string>(Pantalla), mensaje);
                return;
            }

            // Se limita el tamaño para que un lote grande no haga lento el panel
            if (txtLogProceso.TextLength > 100000)
                txtLogProceso.Text = txtLogProceso.Text.Substring(txtLogProceso.TextLength - 50000);

            txtLogProceso.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + mensaje + Environment.NewLine);
        }

        private Label lblSeleccionados;
        private ToolTip _toolTip;

        private void PrepararInterfaz()
        {
            // Ventana redimensionable: en pantallas pequeñas aparecen barras de desplazamiento
            this.AutoScroll = true;
            this.AutoScrollMinSize = this.ClientSize;

            lblSeleccionados = new Label
            {
                AutoSize = true,
                Location = new Point(26, 36),
                Anchor = AnchorStyles.Top | AnchorStyles.Left,
                Font = new Font("Segoe UI", 9f, FontStyle.Regular),
                Text = "0 de 0 documentos seleccionados"
            };
            groupDocumentos.Controls.Add(lblSeleccionados);

            _toolTip = new ToolTip();
            _toolTip.SetToolTip(btnCopiar, "Copiar el RequestId al portapapeles");
            _toolTip.SetToolTip(btnActualizar, "Volver a consultar los documentos de la solicitud");
            _toolTip.SetToolTip(btnIniciarFirma, "Firmar los documentos marcados");

            dgvDocumentos.CellFormatting -= dgvDocumentos_CellFormatting;
            dgvDocumentos.CellFormatting += dgvDocumentos_CellFormatting;

            ActualizarSeleccion();
        }

        /// <summary>Actualiza el contador de documentos marcados y habilita «Iniciar firma» solo si hay alguno.</summary>
        private void ActualizarSeleccion()
        {
            if (IsDisposed || lblSeleccionados == null) return;

            int total = 0;
            int marcados = 0;

            foreach (DataGridViewRow row in dgvDocumentos.Rows)
            {
                if (row.IsNewRow) continue;
                total++;

                if (Convert.ToBoolean(row.Cells[0].Value ?? false))
                    marcados++;
            }

            lblSeleccionados.Text = marcados + " de " + total + " documentos seleccionados";
            btnIniciarFirma.Enabled = marcados > 0 && !_firmando;
        }

        private void dgvDocumentos_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex != colStatus.Index || e.Value == null) return;

            string estado = e.Value.ToString().Trim().ToUpperInvariant();

            if (estado == "ERROR")
            {
                e.CellStyle.ForeColor = Color.FromArgb(176, 0, 32);
                e.CellStyle.Font = new Font(dgvDocumentos.Font, FontStyle.Bold);
            }
            else if (estado == "SIGNING" || estado == "SIGNED")
            {
                e.CellStyle.ForeColor = Color.FromArgb(0, 110, 0);
                e.CellStyle.Font = new Font(dgvDocumentos.Font, FontStyle.Bold);
            }
        }

        private void btnDiagnostico_Click(object sender, EventArgs e)
        {
            logger.Info("Se abrió la ventana de diagnóstico de firma.");

            using (var frm = new FrmDiagnosticoFirma(this))
            {
                frm.ShowDialog(this);
            }
        }

        private void btnCopiar_Click(object sender, EventArgs e)
        {
            if (string.IsNullOrWhiteSpace(txtRequestId.Text)) return;

            try
            {
                Clipboard.SetText(txtRequestId.Text);
                _toolTip.Show("RequestId copiado", btnCopiar, 0, btnCopiar.Height + 2, 1500);
            }
            catch (Exception ex)
            {
                // El portapapeles puede estar ocupado por otro programa
                logger.Warn(ex, "No se pudo copiar el RequestId al portapapeles.");
                MessageBox.Show("No se pudo copiar al portapapeles. Intente nuevamente.", TituloApp, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // Esc cierra la ventana, salvo que haya una firma en curso
            if (keyData == Keys.Escape && !_firmando && !pnlLoader.Visible)
            {
                this.Close();
                return true;
            }

            return base.ProcessCmdKey(ref msg, keyData);
        }
        #endregion

        #region Loader
        private void CrearLoader()
        {
            pnlLoader = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.White,
                Visible = false
            };

            lblLoader = new Label
            {
                AutoSize = false,
                Width = 300,
                Height = 25,
                TextAlign = System.Drawing.ContentAlignment.MiddleCenter,
                Font = new Font("Segoe UI", 10f, FontStyle.Regular),
                Text = "Cargando..."
            };

            pbLoader = new ProgressBar
            {
                Width = 300,
                Height = 20,
                Style = ProgressBarStyle.Marquee,
                MarqueeAnimationSpeed = 30
            };

            btnCancelarLote = new Button
            {
                Width = 130,
                Height = 30,
                Text = "Cancelar lote",
                Visible = false
            };
            btnCancelarLote.Click += btnCancelarLote_Click;

            pnlLoader.Controls.Add(lblLoader);
            pnlLoader.Controls.Add(pbLoader);
            pnlLoader.Controls.Add(btnCancelarLote);
            pnlLoader.Resize += delegate { CentrarLoader(); };

            this.Controls.Add(pnlLoader);
            pnlLoader.BringToFront();
        }

        private void CentrarLoader()
        {
            int x = (pnlLoader.Width - pbLoader.Width) / 2;
            int y = (pnlLoader.Height - (lblLoader.Height + pbLoader.Height + 10)) / 2;

            lblLoader.Location = new Point(x, y);
            pbLoader.Location = new Point(x, y + lblLoader.Height + 10);

            if (btnCancelarLote != null)
                btnCancelarLote.Location = new Point((pnlLoader.Width - btnCancelarLote.Width) / 2, y + lblLoader.Height + pbLoader.Height + 24);
        }

        private void MostrarLoader(bool mostrar, string mensaje = "Cargando...")
        {
            if (pnlLoader == null || IsDisposed) return;

            lblLoader.Text = mensaje;

            if (mostrar)
            {
                CentrarLoader();
                pnlLoader.BringToFront();
            }

            pnlLoader.Visible = mostrar;
            pnlLoader.Refresh();
        }

        private void IniciarProgreso(int total)
        {
            if (pnlLoader == null || IsDisposed) return;

            pbLoader.MarqueeAnimationSpeed = 0;
            pbLoader.Style = ProgressBarStyle.Continuous;
            pbLoader.Minimum = 0;
            pbLoader.Maximum = Math.Max(total, 1);
            pbLoader.Value = 0;

            btnCancelarLote.Enabled = true;
            btnCancelarLote.Visible = true;

            MostrarLoader(true, "Preparando la firma...");
        }

        private void ActualizarProgreso(int hechos, int total, TimeSpan transcurrido)
        {
            if (pnlLoader == null || IsDisposed) return;

            pbLoader.Value = Math.Min(hechos, pbLoader.Maximum);
            lblLoader.Text = $"Firmando {hechos + 1} de {total}  ({transcurrido:hh\\:mm\\:ss})";
            pnlLoader.Refresh();
        }

        private void FinalizarProgreso()
        {
            if (pnlLoader == null || IsDisposed) return;

            btnCancelarLote.Visible = false;
            pbLoader.Style = ProgressBarStyle.Marquee;
            pbLoader.MarqueeAnimationSpeed = 30;
            MostrarLoader(false);
        }

        private void btnCancelarLote_Click(object sender, EventArgs e)
        {
            var respuesta = MessageBox.Show(
                "¿Desea cancelar el lote?\n\nSe terminará el documento en curso y no se firmarán los restantes.",
                TituloApp, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);

            if (respuesta == DialogResult.Yes)
            {
                _cancelarLote = true;
                btnCancelarLote.Enabled = false;
                lblLoader.Text = "Cancelando al terminar el documento actual...";
                logger.Info("Lote: el usuario solicitó cancelar.");
                Pantalla("Cancelación solicitada: se detendrá al terminar el documento en curso.");
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_firmando && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                MessageBox.Show("Hay una firma en curso. Use «Cancelar lote» para detenerla antes de cerrar la ventana.",
                    TituloApp, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            base.OnFormClosing(e);
        }
        #endregion

        #region Lote de firma (progreso y cancelación)
        private class ResultadoLote
        {
            public int Firmados;
            public int ConError;
            public int SinProcesar;
            public bool Cancelado;
            public string MotivoDetencion;
            public List<string> Errores = new List<string>();
        }

        private class DocumentoDelLote
        {
            public string TocId;
            public string FullPath;
            public string SignedFullPath;
        }

        // Para proteger el token: tras esta cantidad de errores seguidos se detiene el lote.
        private const int MaxErroresConsecutivos = 3;

        /// <summary>
        /// Firma los documentos de uno en uno, fuera del hilo de la pantalla, mostrando el avance
        /// y permitiendo cancelar entre documentos. Un error no detiene el lote, salvo que falle
        /// el acceso a la clave del token o se acumulen errores consecutivos.
        /// </summary>
        private async Task<ResultadoLote> FirmarLoteAsync(
            string modo, List<DataGridViewRow> filas, Func<string, string, string> firmar,
            string huella, bool detenerSiFallaLaClave)
        {
            // Los datos de la grilla se leen aquí, en el hilo de la pantalla.
            var documentos = filas.Select(f => new DocumentoDelLote
            {
                TocId = f.Cells["id"]?.Value?.ToString() ?? string.Empty,
                FullPath = f.Cells["colFullPath"]?.Value?.ToString() ?? string.Empty,
                SignedFullPath = f.Cells["colSignedFullPath"]?.Value?.ToString() ?? string.Empty
            }).ToList();

            var lote = new ResultadoLote();
            var reloj = System.Diagnostics.Stopwatch.StartNew();
            int consecutivos = 0;

            _cancelarLote = false;
            _firmando = true;
            IniciarProgreso(documentos.Count);
            logger.Info($"Lote {modo}: inicio con {documentos.Count} documentos.");
            Pantalla("Inicio del lote (" + modo + "): " + documentos.Count + " documentos.");

            try
            {
                for (int i = 0; i < documentos.Count; i++)
                {
                    if (_cancelarLote)
                    {
                        lote.Cancelado = true;
                        lote.SinProcesar = documentos.Count - i;
                        break;
                    }

                    DocumentoDelLote doc = documentos[i];
                    ActualizarProgreso(i, documentos.Count, reloj.Elapsed);

                    string resultado = null;
                    string error = null;
                    bool falloDeClave = false;

                    try
                    {
                        resultado = await Task.Run(() => FirmarUnDocumento(modo, doc, firmar, huella));

                        if (string.IsNullOrEmpty(resultado))
                            error = "No se encontró la clave privada en el certificado.";
                    }
                    catch (Exception ex)
                    {
                        logger.Error(ex, $"Error al firmar el documento {doc.TocId} ({modo}).");
                        error = ex.Message;
                        falloDeClave = detenerSiFallaLaClave && ContieneCryptographicException(ex);
                    }

                    if (error == null)
                    {
                        lote.Firmados++;
                        consecutivos = 0;
                    }
                    else
                    {
                        lote.ConError++;
                        consecutivos++;
                        lote.Errores.Add("Documento " + doc.TocId + ": " + error);
                    }

                    await RegistrarResultadoAsync(doc.TocId, doc.SignedFullPath, error == null ? resultado : null, error);

                    Pantalla(error == null
                        ? "Documento " + doc.TocId + ": firmado (" + (i + 1) + " de " + documentos.Count + ")."
                        : "Documento " + doc.TocId + ": ERROR - " + error);

                    if (falloDeClave)
                    {
                        lote.MotivoDetencion = "Se detuvo el lote: no se pudo usar la clave del token (PIN rechazado o token desconectado). " +
                                               "Para proteger el token no se siguió intentando.";
                        lote.SinProcesar = documentos.Count - i - 1;
                        break;
                    }

                    if (consecutivos >= MaxErroresConsecutivos)
                    {
                        lote.MotivoDetencion = "Se detuvo el lote tras " + MaxErroresConsecutivos + " errores consecutivos.";
                        lote.SinProcesar = documentos.Count - i - 1;
                        break;
                    }
                }
            }
            finally
            {
                _firmando = false;
                FinalizarProgreso();
            }

            logger.Info($"Lote {modo}: firmados {lote.Firmados}, con error {lote.ConError}, sin procesar {lote.SinProcesar}, " +
                        $"cancelado {lote.Cancelado}, duración {reloj.Elapsed:hh\\:mm\\:ss}.");

            Pantalla("Fin del lote: firmados " + lote.Firmados + ", con error " + lote.ConError + ", sin procesar " + lote.SinProcesar +
                     (lote.Cancelado ? ", cancelado por el usuario" : "") + " (" + reloj.Elapsed.ToString("hh\\:mm\\:ss") + ").");
            if (!string.IsNullOrEmpty(lote.MotivoDetencion))
                Pantalla(lote.MotivoDetencion);

            return lote;
        }

        private static string FirmarUnDocumento(string modo, DocumentoDelLote doc, Func<string, string, string> firmar, string huella)
        {
            var cronometro = System.Diagnostics.Stopwatch.StartNew();
            logger.Info($"Firma {modo} doc {doc.TocId}: entrada {DescribirArchivo(doc.FullPath)}.");

            string resultado = firmar(doc.FullPath, doc.SignedFullPath);

            cronometro.Stop();
            logger.Info($"Firma {modo} doc {doc.TocId}: salida {DescribirArchivo(doc.SignedFullPath)}; duración {cronometro.ElapsedMilliseconds} ms; huella {huella}.");

            return resultado;
        }

        private static bool ContieneCryptographicException(Exception ex)
        {
            for (Exception actual = ex; actual != null; actual = actual.InnerException)
            {
                if (actual is CryptographicException)
                    return true;
            }
            return false;
        }

        private void MostrarResumenLote(ResultadoLote lote, int total)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"Documentos firmados: {lote.Firmados} de {total}.");

            if (lote.ConError > 0)
                sb.AppendLine($"Con error: {lote.ConError}.");

            if (lote.SinProcesar > 0)
                sb.AppendLine($"Sin procesar: {lote.SinProcesar}.");

            if (lote.Cancelado)
                sb.AppendLine("El lote fue cancelado por el usuario.");

            if (!string.IsNullOrEmpty(lote.MotivoDetencion))
                sb.AppendLine(lote.MotivoDetencion);

            if (lote.Errores.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Detalle de errores:");
                foreach (string detalle in lote.Errores.Take(10))
                    sb.AppendLine(" - " + detalle);

                if (lote.Errores.Count > 10)
                    sb.AppendLine($" ... y {lote.Errores.Count - 10} más (ver el log).");
            }

            bool todoCorrecto = lote.Firmados == total && lote.ConError == 0 && !lote.Cancelado;

            MessageBox.Show(sb.ToString(), TituloApp, MessageBoxButtons.OK,
                todoCorrecto ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        }
        #endregion

        #region Check de cabecera de la grilla
        private void CrearCheckCabecera()
        {
            // La columna 0 no debe ordenar al hacer clic en la cabecera
            if (dgvDocumentos.Columns.Count > 0)
            {
                dgvDocumentos.Columns[0].SortMode = DataGridViewColumnSortMode.NotSortable;
                dgvDocumentos.Columns[0].HeaderText = string.Empty;
            }

            // Se desuscribe antes por si el evento ya estaba enlazado en el Designer
            dgvDocumentos.CellPainting -= dgvDocumentos_CellPainting;
            dgvDocumentos.CellPainting += dgvDocumentos_CellPainting;

            dgvDocumentos.ColumnHeaderMouseClick -= dgvDocumentos_ColumnHeaderMouseClick;
            dgvDocumentos.ColumnHeaderMouseClick += dgvDocumentos_ColumnHeaderMouseClick;

            dgvDocumentos.CurrentCellDirtyStateChanged -= dgvDocumentos_CurrentCellDirtyStateChanged;
            dgvDocumentos.CurrentCellDirtyStateChanged += dgvDocumentos_CurrentCellDirtyStateChanged;

            dgvDocumentos.CellValueChanged -= dgvDocumentos_CellValueChanged;
            dgvDocumentos.CellValueChanged += dgvDocumentos_CellValueChanged;

            dgvDocumentos.DataBindingComplete -= dgvDocumentos_DataBindingComplete;
            dgvDocumentos.DataBindingComplete += dgvDocumentos_DataBindingComplete;
        }

        private void dgvDocumentos_CellPainting(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex != -1 || e.ColumnIndex != 0) return;

            e.PaintBackground(e.ClipBounds, false);

            var estado = _cabeceraMarcada
                ? CheckBoxState.CheckedNormal
                : CheckBoxState.UncheckedNormal;

            Size glifo = CheckBoxRenderer.GetGlyphSize(e.Graphics, estado);

            Point ubicacion = new Point(
                e.CellBounds.X + (e.CellBounds.Width - glifo.Width) / 2,
                e.CellBounds.Y + (e.CellBounds.Height - glifo.Height) / 2);

            CheckBoxRenderer.DrawCheckBox(e.Graphics, ubicacion, estado);
            e.Handled = true;
        }

        private void dgvDocumentos_CurrentCellDirtyStateChanged(object sender, EventArgs e)
        {
            // Confirma el cambio del check de la fila apenas se hace clic
            if (dgvDocumentos.IsCurrentCellDirty &&
                dgvDocumentos.CurrentCell is DataGridViewCheckBoxCell)
            {
                dgvDocumentos.CommitEdit(DataGridViewDataErrorContexts.Commit);
            }
        }

        private void dgvDocumentos_CellValueChanged(object sender, DataGridViewCellEventArgs e)
        {
            if (e.ColumnIndex == 0 && e.RowIndex >= 0)
            {
                SincronizarCheckCabecera();

                if (!_actualizandoChecks)
                    ActualizarSeleccion();
            }
        }

        private void dgvDocumentos_DataBindingComplete(object sender, DataGridViewBindingCompleteEventArgs e)
        {
            // Al recargar la grilla, la cabecera vuelve a desmarcada
            _cabeceraMarcada = false;
            dgvDocumentos.InvalidateCell(0, -1);
            ActualizarSeleccion();
        }

        private void SincronizarCheckCabecera()
        {
            if (_actualizandoChecks) return;

            bool todas = dgvDocumentos.Rows.Count > 0;

            foreach (DataGridViewRow row in dgvDocumentos.Rows)
            {
                if (row.IsNewRow) continue;

                if (!Convert.ToBoolean(row.Cells[0].Value ?? false))
                {
                    todas = false;
                    break;
                }
            }

            if (_cabeceraMarcada != todas)
            {
                _cabeceraMarcada = todas;
                dgvDocumentos.InvalidateCell(0, -1);
            }
        }
        #endregion


        #region ClickEvent
        private async void btnIniciarFirma_Click(object sender, EventArgs e)
        {
            logger.Info("btnIniciarFirma_Click - Inicio.");

            try
            {
                if (!HayFilasSeleccionadas())
                {
                    MessageBox.Show("No hay filas seleccionadas.", TituloApp, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                bool terminado = false;


                if (rbTokenUSB.Checked)
                {
                    logger.Info("btnIniciarFirma_Click - Modo token USB.");
                    terminado = await ProcesarTokenUSB();
                }

                if (rbArchivoPfx.Checked)
                {
                    logger.Info("btnIniciarFirma_Click - Modo archivo PFX.");
                    terminado = await ProcesarFirmaDigitalConCertificadoYContrasenia();
                }

                if (terminado)
                {
                    logger.Info("Firma finalizada. Cerrando DigitalSignature.");
                    this.Close();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Ocurrió un error al recorrer la grilla: {ex.Message}", TituloApp, MessageBoxButtons.OK, MessageBoxIcon.Error);
                logger.Error(ex, "Ocurrió una excepción al procesar los documentos de la grilla en el botón Iniciar firma.");
            }
            finally
            {
                MostrarLoader(false);
                if (!IsDisposed)
                    ActualizarSeleccion();
            }
        }

        /// <summary>
        /// Firma los documentos marcados con un archivo de certificado. Devuelve true si se firmó
        /// al menos un documento (la ventana puede cerrarse para que DigitalSoft aplique el resultado).
        /// </summary>
        private async Task<bool> ProcesarFirmaDigitalConCertificadoYContrasenia()
        {
            try
            {
                using (var frmUploadFiles = new FrmUploadFiles())
                {
                    var dialogResult = frmUploadFiles.ShowDialog();

                    if (dialogResult != DialogResult.OK)
                    {
                        logger.Info("El usuario canceló la selección de archivos en FrmUploadFiles.");
                        return false;
                    }

                    var certificado = frmUploadFiles.Certificado;
                    var password = frmUploadFiles.Password;

                    if (!ConfirmarVigenciaCertificadoArchivo(certificado, password))
                        return false;

                    var filas = ObtenerFilasSeleccionadas();

                    if (filas.Count == 0)
                    {
                        logger.Warn("No hay filas con el checkbox marcado en la grilla.");
                        MessageBox.Show("Por favor, seleccione al menos un documento marcando su casilla.",
                            TituloApp, MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return false;
                    }

                    ResultadoLote lote = await FirmarLoteAsync(
                        "PFX", filas,
                        (ruta, destino) => GenerarFirmaDigitalConCertificadoYContrasenia(ruta, destino, certificado, password),
                        _huellaCertificadoArchivo, false);

                    CargarGrilla();
                    MostrarResumenLote(lote, filas.Count);

                    return lote.Firmados > 0;
                }
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Ocurrió una excepción al procesar la firma digital.");
                MessageBox.Show("Error al procesar la firma digital:\n\n" + ex.Message, TituloApp, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
        }

        internal string GenerarFirmaDigitalConCertificadoYContrasenia(string fullPath, string signedFullPath, string certificate, string password)
        {
            try
            {
                using (PdfReader pdfReader = new PdfReader(fullPath))
                {
                    Pkcs12Store pfxKeyStore = new Pkcs12StoreBuilder().Build();

                    using (Stream stream = new FileStream(certificate, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        pfxKeyStore.Load(stream, password.ToCharArray());

                        using (FileStream fsDestino = new FileStream(signedFullPath, FileMode.Create))
                        {
                            PdfStamper pdfStamper = PdfStamper.CreateSignature(pdfReader, fsDestino, '\0', null, true);

                            PdfSignatureAppearance signatureAppearance = pdfStamper.SignatureAppearance;
                            signatureAppearance.Reason = "Digital Signature Reason";
                            signatureAppearance.Location = "Digital Signature Location";

                            // Set the signature appearance location (in points)
                            float x = 360;
                            float y = 130;
                            signatureAppearance.Acro6Layers = false;

                            signatureAppearance.Reason = "Este documento está assinado digitalmente pelo Estado Peru";
                            signatureAppearance.Location = "Lima, Peru";
                            signatureAppearance.SignDate = DateTime.Now;

                            signatureAppearance.Layer4Text = PdfSignatureAppearance.questionMark;
                            signatureAppearance.SetVisibleSignature(new iTextSharp.text.Rectangle(x, y, x + 150, y + 50), 1, "signature");

                            string alias = pfxKeyStore.Aliases.Cast<string>().FirstOrDefault(entryAlias => pfxKeyStore.IsKeyEntry(entryAlias));
                            var bcCert = pfxKeyStore.GetCertificate(alias).Certificate;

                            if (alias == null)
                                return null;


                            ICipherParameters privateKey = pfxKeyStore.GetKey(alias).Key;
                            IExternalSignature pks = new PrivateKeySignature(privateKey, DigestAlgorithms.SHA256);
                            MakeSignature.SignDetached(signatureAppearance, pks, new
                            Org.BouncyCastle.X509.X509Certificate[] { bcCert },
                            null, null, null, 0, CryptoStandard.CMS);

                            X509Certificate2 cert = new X509Certificate2(DotNetUtilities.ToX509Certificate(bcCert));

                            return ConstruirResultadoFirma(cert);
                        }
                    }
                }

            }
            catch (Exception ex)
            {
                logger.Error("Error al generar la firma digital: " + ex.Message);
                return null;
            }
        }

        private void btnActualizar_Click(object sender, EventArgs e)
        {
            CargarGrilla();
        }
        #endregion

        #region ProcesarTokenUSB
        private async Task<bool> ProcesarTokenUSB()
        {
            var filas = ObtenerFilasSeleccionadas();

            if (filas.Count == 0)
            {
                logger.Warn("No hay filas con el checkbox marcado en la grilla.");
                MessageBox.Show("Por favor, seleccione al menos un documento marcando su casilla.",
                    TituloApp, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }

            // El certificado se elige una sola vez para todo el lote
            X509Certificate2 cert = SeleccionarCertificadoToken();
            if (cert == null)
                return false; // sin certificado o el usuario canceló

            ResultadoLote lote = await FirmarLoteAsync(
                "token", filas,
                (ruta, destino) => FirmaTokenUSB(ruta, destino, cert),
                cert.Thumbprint, true);

            CargarGrilla(); // una sola vez, al terminar
            MostrarResumenLote(lote, filas.Count);

            return lote.Firmados > 0;
        }

        /// <summary>
        /// Muestra los certificados del token (nunca elige uno automáticamente), pide
        /// confirmar si el elegido no está vigente y comprueba el acceso a la clave, momento
        /// en que Windows solicita el PIN. Devuelve null si no hay certificados de token, si el
        /// usuario cancela o si no se puede acceder a la clave; en esos casos no se firma nada.
        /// </summary>
        private X509Certificate2 SeleccionarCertificadoToken()
        {
            int conClave;
            int descartados;
            List<string> proveedoresDescartados;
            List<CertificadoToken> disponibles = CertificadosFirma.ListarCertificadosToken(out conClave, out descartados, out proveedoresDescartados);

            logger.Info($"Modo token USB: certificados con clave en el almacén: {conClave}; del token: {disponibles.Count}; descartados por no ser del token: {descartados}.");
            Pantalla("Token: " + disponibles.Count + " certificado(s) del token; " + descartados + " de software descartado(s).");

            if (proveedoresDescartados.Count > 0)
                logger.Info("Modo token USB: proveedores de clave de los certificados descartados: " + string.Join("; ", proveedoresDescartados) + ".");

            if (disponibles.Count == 0)
            {
                Pantalla("No se encontró ningún certificado del token.");
                MessageBox.Show(
                    "No se encontró ningún certificado del token.\n\n" +
                    "Conecte el token, verifique que el software del token (CryptoIDE) esté instalado\n" +
                    "y vuelva a intentarlo. Los certificados instalados en el equipo no se usan en este modo.",
                    TituloApp, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return null;
            }

            CertificadoToken elegido;
            using (var frm = new FrmSeleccionCertificado(disponibles))
            {
                if (frm.ShowDialog(this) != DialogResult.OK || frm.Seleccionado == null)
                {
                    logger.Info("Modo token USB: el usuario canceló la selección del certificado.");
                    Pantalla("Selección de certificado cancelada.");
                    return null;
                }
                elegido = frm.Seleccionado;
            }

            X509Certificate2 cert = elegido.Certificado;
            logger.Info($"Modo token USB: certificado elegido, huella {cert.Thumbprint}, estado {elegido.Estado}.");
            Pantalla("Certificado elegido; estado: " + elegido.Estado + ".");

            if (!elegido.Vigente)
            {
                var respuesta = MessageBox.Show(
                    "El certificado seleccionado está en estado: " + elegido.Estado + ".\n" +
                    "Vigencia: del " + cert.NotBefore.ToString("dd/MM/yyyy") + " al " + cert.NotAfter.ToString("dd/MM/yyyy") + ".\n\n" +
                    "Una firma hecha con un certificado no vigente puede no ser válida al verificarla.\n\n" +
                    "¿Desea firmar de todos modos?",
                    TituloApp, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);

                if (respuesta != DialogResult.Yes)
                {
                    logger.Info($"Modo token USB: el usuario NO aceptó firmar con un certificado {elegido.Estado}; huella {cert.Thumbprint}.");
                    Pantalla("No se aceptó firmar con un certificado " + elegido.Estado + ". No se firmó nada.");
                    return null;
                }

                logger.Info($"Modo token USB: el usuario aceptó firmar con un certificado {elegido.Estado}; huella {cert.Thumbprint}.");
                Pantalla("Se aceptó firmar con un certificado " + elegido.Estado + ".");
            }

            var cronometroPin = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                // Aquí Windows solicita el PIN del token (si no está en memoria).
                CertificadosFirma.ProbarAccesoAClave(cert);
                cronometroPin.Stop();
                logger.Info($"Modo token USB: acceso a la clave correcto en {cronometroPin.ElapsedMilliseconds} ms (incluye el PIN, si se solicitó); huella {cert.Thumbprint}.");
                Pantalla("Acceso a la clave del token correcto.");
            }
            catch (CryptographicException ex)
            {
                cronometroPin.Stop();
                logger.Warn(ex, $"Modo token USB: no se pudo acceder a la clave del certificado tras {cronometroPin.ElapsedMilliseconds} ms (PIN cancelado o incorrecto); huella {cert.Thumbprint}.");
                Pantalla("No se pudo acceder a la clave del token (PIN cancelado o incorrecto). No se firmó nada.");
                MessageBox.Show(
                    "No se pudo acceder a la clave del token.\n\n" +
                    "Verifique el PIN y que el token siga conectado. No se firmó ningún documento.\n\n" +
                    "Atención: si el PIN fue incorrecto, tenga cuidado. Demasiados intentos fallidos pueden bloquear el token.",
                    TituloApp, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return null;
            }

            return cert;
        }

        /// <summary>
        /// Firma un PDF con el certificado indicado. Devuelve el JSON con los datos
        /// del certificado, o lanza una excepción si algo falla.
        /// </summary>
        internal string FirmaTokenUSB(string rutaOrigen, string rutaDestino, X509Certificate2 cert)
        {
            

            if (string.IsNullOrWhiteSpace(rutaOrigen))
                throw new ArgumentException("La ruta del PDF de entrada está vacía.");

            if (string.IsNullOrWhiteSpace(rutaDestino))
                throw new ArgumentException("La ruta del PDF destino está vacía.");

            if (!System.IO.File.Exists(rutaOrigen))
                throw new FileNotFoundException("El PDF de entrada no existe.", rutaOrigen);

            string directorioDestino = Path.GetDirectoryName(rutaDestino);

            if (!string.IsNullOrWhiteSpace(directorioDestino) && !Directory.Exists(directorioDestino))
                Directory.CreateDirectory(directorioDestino);

            Firma.SignHashed(
                rutaOrigen,
                rutaDestino,
                cert,
                "Valor Legal",
                "DigitalSoft",
                false,
                false,
                "");

            if (!System.IO.File.Exists(rutaDestino))
                throw new FileNotFoundException("La operación terminó, pero no se encontró el PDF destino.", rutaDestino);

            return ConstruirResultadoFirma(cert);
        }

        #endregion

        #region ProcesarArchivoPFXConContrasenia

        /// <summary>
        /// Describe un archivo para el log sin exponer su ruta: SHA-256 y tamaño.
        /// </summary>
        internal static string DescribirArchivo(string ruta)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(ruta) || !File.Exists(ruta))
                    return "no disponible";

                using (SHA256 sha256 = SHA256.Create())
                using (FileStream fs = new FileStream(ruta, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    string hash = BitConverter.ToString(sha256.ComputeHash(fs)).Replace("-", "");
                    return "SHA-256 " + hash + ", " + fs.Length + " bytes";
                }
            }
            catch (Exception ex)
            {
                return "no se pudo leer (" + ex.GetType().Name + ")";
            }
        }

        /// <summary>
        /// Comprueba la vigencia y el uso de clave del certificado del archivo antes de firmar.
        /// Si no está vigente, avisa con la fecha y pide confirmar. Devuelve false si el usuario
        /// decide no firmar. Si no se puede leer el archivo, devuelve true: lo informa el flujo existente.
        /// </summary>
        internal bool ConfirmarVigenciaCertificadoArchivo(string certificado, string password)
        {
            string estado;
            DateTime desde;
            DateTime hasta;
            bool sinUsoFirma = false;
            _huellaCertificadoArchivo = "no disponible";

            try
            {
                Pkcs12Store store = new Pkcs12StoreBuilder().Build();
                using (Stream stream = new FileStream(certificado, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    store.Load(stream, password.ToCharArray());
                }

                string alias = store.Aliases.Cast<string>().FirstOrDefault(a => store.IsKeyEntry(a));
                if (alias == null)
                    return true;

                Org.BouncyCastle.X509.X509Certificate bc = store.GetCertificate(alias).Certificate;
                _huellaCertificadoArchivo = CertificadosFirma.HuellaDe(bc.GetEncoded());
                desde = bc.NotBefore.ToLocalTime();
                hasta = bc.NotAfter.ToLocalTime();
                estado = CertificadosFirma.EstadoVigencia(desde, hasta);

                bool[] uso = bc.GetKeyUsage();
                if (uso != null)
                    sinUsoFirma = !(uso[0] || uso[1]);
            }
            catch (Exception ex)
            {
                logger.Warn("Modo archivo PFX: no se pudo comprobar la vigencia del certificado: " + ex.Message);
                return true;
            }

            logger.Info("Modo archivo PFX: certificado " + estado + (sinUsoFirma ? " (sin uso de firma)" : "") + "; huella " + _huellaCertificadoArchivo + ".");

            if (estado == CertificadosFirma.EstadoVigente && !sinUsoFirma)
                return true;

            string motivo = estado != CertificadosFirma.EstadoVigente
                ? "El certificado está en estado: " + estado + ".\nVigencia: del " + desde.ToString("dd/MM/yyyy") + " al " + hasta.ToString("dd/MM/yyyy") + ".\n\n"
                : "El certificado no tiene el uso de clave de firma digital.\n\n";

            var respuesta = MessageBox.Show(
                motivo +
                "Una firma hecha con este certificado puede no ser válida al verificarla.\n\n" +
                "¿Desea firmar de todos modos?",
                TituloApp, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);

            if (respuesta != DialogResult.Yes)
            {
                logger.Info("Modo archivo PFX: el usuario NO aceptó firmar con el certificado " + estado + "; huella " + _huellaCertificadoArchivo + ".");
                Pantalla("No se aceptó firmar con el certificado " + estado + ". No se firmó nada.");
                return false;
            }

            logger.Info("Modo archivo PFX: el usuario aceptó firmar con el certificado " + estado + (sinUsoFirma ? " (sin uso de firma)" : "") + "; huella " + _huellaCertificadoArchivo + ".");
            Pantalla("Se aceptó firmar con un certificado " + estado + ".");
            return true;
        }

        /// <summary>
        /// Firma un PDF con un archivo PFX. Devuelve el JSON con los datos del certificado,
        /// o null si el PFX no contiene clave privada.
        /// </summary>
        private string FirmaCertificadoConContrasenia(string fullPath, string signedFullPath, string certificado, string password)
        {
            PdfReader pdfReader = null;
            FileStream salida = null;

            try
            {
                pdfReader = new PdfReader(fullPath);

                Org.BouncyCastle.Pkcs.Pkcs12Store pfxKeyStore = new Org.BouncyCastle.Pkcs.Pkcs12StoreBuilder().Build();

                using (Stream stream = new FileStream(certificado, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    pfxKeyStore.Load(stream, password.ToCharArray());
                }

                string alias = pfxKeyStore.Aliases.Cast<string>()
                                            .FirstOrDefault(entryAlias => pfxKeyStore.IsKeyEntry(entryAlias));

                // Sin clave privada no se firma: se sale antes de crear el PDF destino
                if (alias == null)
                    return null;

                Org.BouncyCastle.X509.X509Certificate bcCert = pfxKeyStore.GetCertificate(alias).Certificate;

                string directorioDestino = Path.GetDirectoryName(signedFullPath);

                if (!string.IsNullOrWhiteSpace(directorioDestino) && !Directory.Exists(directorioDestino))
                    Directory.CreateDirectory(directorioDestino);

                salida = new FileStream(signedFullPath, FileMode.Create);

                PdfStamper pdfStamper = PdfStamper.CreateSignature(pdfReader, salida, '\0', null, true);

                PdfSignatureAppearance signatureAppearance = pdfStamper.SignatureAppearance;

                float x = 360;
                float y = 130;
                signatureAppearance.Acro6Layers = false;

                signatureAppearance.Reason = "Este documento está assignado digitalmente para Estado Peru";
                signatureAppearance.Location = "Lima, Peru";
                signatureAppearance.SignDate = DateTime.Now;

                signatureAppearance.Layer4Text = PdfSignatureAppearance.questionMark;
                signatureAppearance.SetVisibleSignature(
                    new iTextSharp.text.Rectangle(x, y, x + 150, y + 50), 1, "signature");

                ICipherParameters privateKey = pfxKeyStore.GetKey(alias).Key;
                IExternalSignature pks = new iTextSharp.text.pdf.security.PrivateKeySignature(privateKey, DigestAlgorithms.SHA256);

                MakeSignature.SignDetached(
                    signatureAppearance, pks,
                    new Org.BouncyCastle.X509.X509Certificate[] { bcCert },
                    null, null, null, 0, CryptoStandard.CMS);

                //pdfStamper.Close();

                // Se convierte a X509Certificate2 para que el JSON sea igual al del token
                X509Certificate2 cert = new X509Certificate2(DotNetUtilities.ToX509Certificate(bcCert));

                return ConstruirResultadoFirma(cert);
            }
            finally
            {
                if (salida != null)
                    salida.Dispose();

                if (pdfReader != null)
                    pdfReader.Close();
            }
        }
        #endregion

        #region Utilidades compartidas
        /// <summary>
        /// Arma el JSON con los datos del certificado usado para firmar.
        /// Se usa tanto para el token USB como para el archivo PFX.
        /// </summary>
        private static string ConstruirResultadoFirma(X509Certificate2 cert)
        {

            List<string> ous = ObtenerValoresSubject(cert.Subject, "OU");


            var resultado = new
            {
                nombreFedatario = cert.GetNameInfo(X509NameType.SimpleName, false), // CN del titular
                fechaDesde = cert.NotBefore.ToString(),
                fechaHasta = cert.NotAfter.ToString(),
                emitidoPor = cert.GetNameInfo(X509NameType.SimpleName, true),       // CN del emisor
                versionDigitalSignature = cert.Version,
                algoritmo = cert.SignatureAlgorithm.FriendlyName,
                asunto = cert.Subject,
                emisor = cert.GetNameInfo(X509NameType.SimpleName, true),
                datosFedatario01 = ous.Count > 0 ? ous[0] : null,
                datosFedatario02 = ous.Count > 1 ? ous[1] : null,
            };

            return JsonConvert.SerializeObject(resultado);
        }

        /// <summary>
        /// Devuelve todos los valores de un atributo del Subject (por ejemplo "OU").
        /// Respeta valores entre comillas que contengan comas.
        /// </summary>
        private static List<string> ObtenerValoresSubject(string subject, string atributo)
        {
            var valores = new List<string>();
            if (string.IsNullOrEmpty(subject)) return valores;

            var partes = new List<string>();
            var actual = new StringBuilder();
            bool enComillas = false;

            foreach (char c in subject)
            {
                if (c == '"') enComillas = !enComillas;

                if (c == ',' && !enComillas)
                {
                    partes.Add(actual.ToString());
                    actual.Clear();
                }
                else
                {
                    actual.Append(c);
                }
            }
            partes.Add(actual.ToString());

            string prefijo = atributo + "=";

            foreach (string parte in partes)
            {
                string p = parte.Trim();
                if (p.StartsWith(prefijo, StringComparison.OrdinalIgnoreCase))
                    valores.Add(p.Substring(prefijo.Length).Trim('"'));
            }

            return valores;
        }

        private List<DataGridViewRow> ObtenerFilasSeleccionadas()
        {
            var filas = new List<DataGridViewRow>();

            foreach (DataGridViewRow row in dgvDocumentos.Rows)
            {
                if (row == null || row.IsNewRow) continue;

                var chk = row.Cells[0] as DataGridViewCheckBoxCell;
                if (chk != null && Convert.ToBoolean(chk.Value ?? false))
                    filas.Add(row);
            }

            return filas;
        }

        private bool HayFilasSeleccionadas()
        {
            try
            {
                if (dgvDocumentos == null)
                {
                    logger.Warn("Intento de validar filas seleccionadas pero dgvDocumentos es null.");
                    return false;
                }

                foreach (DataGridViewRow row in dgvDocumentos.Rows)
                {
                    if (row == null || row.IsNewRow)
                        continue;

                    // Intentar por la celda esperada en la columna 0
                    var cellCheckBox = row.Cells.Count > 0 ? row.Cells[0] as DataGridViewCheckBoxCell : null;

                    if (cellCheckBox != null)
                    {
                        if (Convert.ToBoolean(cellCheckBox.Value ?? false))
                            return true;
                    }
                    else
                    {
                        // Si no hay checkbox en la posición 0, buscar cualquier celda tipo checkbox
                        foreach (DataGridViewCell cell in row.Cells)
                        {
                            if (cell is DataGridViewCheckBoxCell &&
                                Convert.ToBoolean(cell.Value ?? false))
                            {
                                return true;
                            }
                        }
                    }
                }

                return false;
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Ocurrió una excepción al validar si hay filas seleccionadas.");
                return false;
            }
        }
        #endregion

        #region API
        /// <summary>
        /// Informa a la API el resultado de la firma de un documento (SIGNED o ERROR).
        /// </summary>
        private async Task RegistrarResultadoAsync(
            string tocId, string signedFullPath, string signatureResult, string errorMessage)
        {
            bool ok = signatureResult != null && errorMessage == null;

            var dto = new UpdateSignatureDocumentDto
            {
                RequestId = _requestId,
                SignedFileName = Path.GetFileName(signedFullPath),
                SignedFullPath = signedFullPath,
                Status = ok ? "SIGNING" : "ERROR",
                ErrorCode = ok ? null : "SIGN_FAILED",
                ErrorMessage = ok ? null : errorMessage,
                SignatureResult = ok ? signatureResult : null
            };

            try
            {
                // Loguear el DTO que se va a enviar (serializado)
                string dtoJson = JsonConvert.SerializeObject(dto);
                logger.Info($"Enviando actualización a la API para doc {tocId}. DTO: {dtoJson}");
            }
            catch (Exception ex)
            {
                // No detener el flujo por un error al loguear
                logger.Warn(ex, "Error al serializar el DTO para logging antes de enviar a la API.");
            }

            var response = await ActualizarDocumentoFirmadoAsync(Convert.ToInt32(tocId), dto);

            if (!response.Success)
            {
                logger.Warn($"La API rechazó la actualización del doc {tocId}: {response.StatusCode} - {response.Message}");
                Pantalla("Documento " + tocId + ": la API rechazó el registro (" + response.StatusCode + ").");
            }
            else
                logger.Info($"Actualización exitosa del doc {tocId}: {response.StatusCode} - {response.Message}");
        }

        private async Task<UpdateSignatureDocumentResponse> ActualizarDocumentoFirmadoAsync(int tocId, UpdateSignatureDocumentDto request)
        {
            var resultado = new UpdateSignatureDocumentResponse();

            try
            {
                string json = JsonConvert.SerializeObject(request);

                using (var content = new StringContent(json, Encoding.UTF8, "application/json"))
                using (HttpResponseMessage resp = await _http.PutAsync("document/" + tocId.ToString(), content))
                {
                    string body = await resp.Content.ReadAsStringAsync();

                    resultado.StatusCode = (int)resp.StatusCode;
                    resultado.Success = resp.IsSuccessStatusCode;
                    resultado.RawBody = body;

                    if (!string.IsNullOrWhiteSpace(body))
                    {
                        try
                        {
                            var parsed = JsonConvert.DeserializeObject<UpdateSignatureDocumentResponse>(body);
                            if (parsed != null) resultado.Message = parsed.Message;
                        }
                        catch (JsonException)
                        {
                            // La API devolvió texto plano u otro formato
                            resultado.Message = body;
                        }
                    }

                    if (!resp.IsSuccessStatusCode && string.IsNullOrEmpty(resultado.Message))
                        resultado.Message = resp.ReasonPhrase;
                }
            }
            catch (Exception ex)
            {
                resultado.Success = false;
                resultado.Message = "No se pudo conectar con la API: " + ex.Message;
            }

            return resultado;
        }

        public class UpdateSignatureDocumentDto
        {
            public Guid RequestId { get; set; }
            public string SignedFileName { get; set; }
            public string SignedFullPath { get; set; }
            public string Status { get; set; }
            public string ErrorCode { get; set; }
            public string ErrorMessage { get; set; }
            public string SignatureResult { get; set; }
        }
        #endregion

        private void dgvDocumentos_ColumnHeaderMouseClick(object sender, DataGridViewCellMouseEventArgs e)
        {
            if (e.ColumnIndex != 0) return;

            dgvDocumentos.EndEdit();

            bool nuevoValor = !_cabeceraMarcada;   // se calcula una sola vez

            _actualizandoChecks = true;
            try
            {
                foreach (DataGridViewRow row in dgvDocumentos.Rows)
                {
                    if (row.IsNewRow) continue;
                    row.Cells[0].Value = nuevoValor;
                }
            }
            finally
            {
                _actualizandoChecks = false;
            }

            _cabeceraMarcada = nuevoValor;

            dgvDocumentos.InvalidateCell(0, -1);
            dgvDocumentos.Refresh();
            ActualizarSeleccion();
        }
    }
}