using System;
using System.Collections.Generic;
using System.Configuration;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace DigitalSignature
{
    /// <summary>
    /// Certificado del almacén de Windows cuya clave está en un token o tarjeta inteligente.
    /// </summary>
    public class CertificadoToken
    {
        public X509Certificate2 Certificado { get; set; }
        public string Proveedor { get; set; }
        public string Estado { get; set; }
        public bool Vigente { get; set; }
    }

    /// <summary>
    /// Utilidades para reconocer certificados de token y evaluar su vigencia.
    /// No accede a la clave privada, por lo que no provoca la solicitud del PIN.
    /// </summary>
    public static class CertificadosFirma
    {
        public const string EstadoVigente = "Vigente";
        public const string EstadoVencido = "Vencido";
        public const string EstadoNoVigente = "Aún no vigente";

        // Fragmentos del nombre del proveedor de claves que identifican un token o tarjeta.
        // Se pueden reemplazar con la clave "ProveedoresToken" (separada por comas) de App.config.
        private static readonly string[] ProveedoresTokenPorDefecto =
            new string[] { "Smart Card", "CryptoID" };

        private const uint CERT_KEY_PROV_INFO_PROP_ID = 2;

        [DllImport("crypt32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CertGetCertificateContextProperty(
            IntPtr pCertContext, uint dwPropId, IntPtr pvData, ref uint pcbData);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct CRYPT_KEY_PROV_INFO
        {
            [MarshalAs(UnmanagedType.LPWStr)]
            public string pwszContainerName;
            [MarshalAs(UnmanagedType.LPWStr)]
            public string pwszProvName;
            public uint dwProvType;
            public uint dwFlags;
            public uint cProvParam;
            public IntPtr rgProvParam;
            public uint dwKeySpec;
        }

        /// <summary>
        /// Nombre del proveedor de la clave privada del certificado, o null si el certificado
        /// no tiene clave asociada. Lee una propiedad del certificado; no abre la clave.
        /// </summary>
        public static string ObtenerProveedorClave(X509Certificate2 cert)
        {
            if (cert == null)
                return null;

            uint size = 0;
            if (!CertGetCertificateContextProperty(cert.Handle, CERT_KEY_PROV_INFO_PROP_ID, IntPtr.Zero, ref size) || size == 0)
                return null;

            IntPtr buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                if (!CertGetCertificateContextProperty(cert.Handle, CERT_KEY_PROV_INFO_PROP_ID, buffer, ref size))
                    return null;

                CRYPT_KEY_PROV_INFO info = (CRYPT_KEY_PROV_INFO)Marshal.PtrToStructure(buffer, typeof(CRYPT_KEY_PROV_INFO));
                return info.pwszProvName;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        /// <summary>
        /// Indica si el proveedor de la clave corresponde a un token o tarjeta inteligente.
        /// </summary>
        public static bool EsProveedorDeToken(string proveedor)
        {
            if (string.IsNullOrWhiteSpace(proveedor))
                return false;

            return ObtenerProveedoresToken().Any(p =>
                proveedor.IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static string[] ObtenerProveedoresToken()
        {
            string configurado = ConfigurationManager.AppSettings["ProveedoresToken"];
            if (string.IsNullOrWhiteSpace(configurado))
                return ProveedoresTokenPorDefecto;

            string[] lista = configurado
                .Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim())
                .Where(s => s.Length > 0)
                .ToArray();

            return lista.Length > 0 ? lista : ProveedoresTokenPorDefecto;
        }

        /// <summary>
        /// Estado de vigencia de un certificado con fechas en hora local.
        /// </summary>
        public static string EstadoVigencia(DateTime notBefore, DateTime notAfter)
        {
            DateTime ahora = DateTime.Now;
            if (ahora < notBefore)
                return EstadoNoVigente;
            if (ahora > notAfter)
                return EstadoVencido;
            return EstadoVigente;
        }

        /// <summary>
        /// Indica si el certificado permite firma digital o no repudio.
        /// Un certificado sin la extensión de uso de clave se considera válido.
        /// </summary>
        public static bool PermiteFirma(X509Certificate2 cert)
        {
            foreach (X509Extension ext in cert.Extensions)
            {
                X509KeyUsageExtension ku = ext as X509KeyUsageExtension;
                if (ku != null)
                {
                    return (ku.KeyUsages & X509KeyUsageFlags.DigitalSignature) != 0
                        || (ku.KeyUsages & X509KeyUsageFlags.NonRepudiation) != 0;
                }
            }
            return true;
        }

        /// <summary>
        /// Lista los certificados del usuario cuya clave está en un token, incluidos los
        /// vencidos o aún no vigentes (con su estado). "descartados" cuenta los certificados
        /// del almacén con clave que no son de token; "proveedoresDescartados" lista, sin repetir,
        /// el nombre del proveedor de la clave de cada uno (no es un dato personal).
        /// </summary>
        public static List<CertificadoToken> ListarCertificadosToken(out int conClave, out int descartados, out List<string> proveedoresDescartados)
        {
            var resultado = new List<CertificadoToken>();
            conClave = 0;
            descartados = 0;
            proveedoresDescartados = new List<string>();

            using (X509Store store = new X509Store(StoreName.My, StoreLocation.CurrentUser))
            {
                store.Open(OpenFlags.ReadOnly);

                foreach (X509Certificate2 c in store.Certificates)
                {
                    string proveedor = ObtenerProveedorClave(c);
                    if (proveedor == null)
                        continue; // sin clave privada asociada

                    conClave++;

                    if (!EsProveedorDeToken(proveedor))
                    {
                        descartados++;
                        if (!proveedoresDescartados.Contains(proveedor))
                            proveedoresDescartados.Add(proveedor);
                        continue;
                    }

                    string estado = EstadoVigencia(c.NotBefore, c.NotAfter);
                    if (!PermiteFirma(c))
                        estado = estado + " (sin uso de firma)";

                    resultado.Add(new CertificadoToken
                    {
                        Certificado = c,
                        Proveedor = proveedor,
                        Estado = estado,
                        Vigente = estado == EstadoVigente
                    });
                }
            }

            return resultado;
        }

        /// <summary>
        /// Huella (SHA-1 en hexadecimal) de un certificado codificado en DER; coincide con
        /// X509Certificate2.Thumbprint.
        /// </summary>
        public static string HuellaDe(byte[] certificadoDer)
        {
            using (SHA1 sha1 = SHA1.Create())
            {
                return BitConverter.ToString(sha1.ComputeHash(certificadoDer)).Replace("-", "");
            }
        }

        /// <summary>
        /// Firma un hash de prueba con la clave del certificado. Con un token, esto hace que
        /// Windows solicite el PIN (si no está en memoria). Lanza CryptographicException si
        /// no se puede acceder a la clave o se cancela el PIN.
        /// </summary>
        public static void ProbarAccesoAClave(X509Certificate2 cert)
        {
            using (RSA rsa = cert.GetRSAPrivateKey())
            {
                if (rsa == null)
                    throw new CryptographicException("No se pudo obtener la clave privada RSA.");

                byte[] hash;
                using (SHA256 sha256 = SHA256.Create())
                {
                    hash = sha256.ComputeHash(Encoding.UTF8.GetBytes("DigitalSignature-prueba-de-acceso"));
                }

                rsa.SignHash(hash, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            }
        }
    }
}
