namespace Delobytes.App.Backend.Catalog.Domain.Enums;

public enum ProductPhotoStatus
{
    /// <summary>Row created but the blob has not been uploaded yet.</summary>
    Pending = 0,

    /// <summary>Blob uploaded and available.</summary>
    Uploaded = 1,

    /// <summary>Download or upload failed; see ErrorMessage.</summary>
    Failed = 2,

    /// <summary>Blob scheduled for deletion, row retained during the grace period, never returned to clients.</summary>
    Removed = 3
}
