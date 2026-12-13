using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;

namespace ViMarkdown;

// The OS may request the bitmap after SetDataAsync has returned. Its lifetime
// belongs to the clipboard transfer, not to the method that initiates copying.
public sealed class ClipboardImageData : IDataTransfer, IAsyncDataTransfer
{
    private Bitmap? _bitmap;
    private readonly DataTransferItem[] _items;

    public ClipboardImageData(byte[] png, DataTransferItem? item = null)
    {
        using var stream = new MemoryStream(png);
        _bitmap = new Bitmap(stream);
        item ??= new DataTransferItem();
        item.Set(DataFormat.Bitmap, () => _bitmap);
        _items = [item];
    }

    internal static async Task SetPngAsync(IClipboard clipboard, byte[] png)
    {
        IAsyncDataTransfer transfer;
        if (OperatingSystem.IsMacOS())
        {
            // The native PNG representation preserves the original pixel bounds on macOS.
            var data = new DataTransfer();
            data.Add(DataTransferItem.Create(DataFormat.CreateBytesPlatformFormat("public.png"), png));
            transfer = data;
        }
        else
            transfer = new ClipboardImageData(png);

        try { await clipboard.SetDataAsync(transfer); }
        catch
        {
            transfer.Dispose();
            throw;
        }
    }

    public IReadOnlyList<DataFormat> Formats => _items[0].Formats;
    IReadOnlyList<IDataTransferItem> IDataTransfer.Items => _items;
    IReadOnlyList<IAsyncDataTransferItem> IAsyncDataTransfer.Items => _items;

    public void Dispose()
    {
        var bitmap = _bitmap;
        _bitmap = null;
        bitmap?.Dispose();
    }
}
