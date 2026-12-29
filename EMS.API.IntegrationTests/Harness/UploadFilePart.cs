namespace EMS.API.IntegrationTests.Harness;

/// <summary>
/// One file in an <see cref="UploadBody"/> (B26): the form field name, the file name the browser would send,
/// the content type and the bytes (usually from <see cref="UploadTestFiles"/>).
/// </summary>
/// <param name="FieldName">Form field the API binds the file to, e.g. "file".</param>
/// <param name="FileName">File name sent in the part's Content-Disposition, e.g. "b26-01 contract.pdf".</param>
/// <param name="ContentType">Content type of the part, e.g. "application/pdf".</param>
/// <param name="Bytes">The file content. Never changed by the harness, so one array can be sent many times.</param>
public sealed record UploadFilePart(string FieldName, string FileName, string ContentType, byte[] Bytes)
{
    /// <summary>A minimal PDF from <see cref="UploadTestFiles.Pdf"/> in the "file" field.</summary>
    public static UploadFilePart Pdf(string fileName, string marker)
        => new("file", fileName, "application/pdf", UploadTestFiles.Pdf(marker));
}
