namespace DigitalSignatureAPI.DTOs
{
    public class UpdateSignatureDocumentDto
    {
        /// <summary>Solicitud a la que pertenece el documento. Opcional: un cliente anterior no lo envía.</summary>
        public Guid? RequestId { get; set; }
        public string SignedFileName { get; set; }
        public string SignedFullPath { get; set; }
        public string Status { get; set; }
        public string ErrorCode { get; set; }
        public string ErrorMessage { get; set; }
        public string SignatureResult { get; set; }
    }
}
