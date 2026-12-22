namespace Codex.ContentImport.Pdf;

/// <summary>An error whose message the tool wrote itself, so it is safe to print: it never holds a path, a file name or book content.</summary>
public class PdfImportException(string message) : Exception(message);
