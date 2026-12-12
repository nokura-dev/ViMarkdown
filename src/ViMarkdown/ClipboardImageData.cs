using Avalonia.Input;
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
