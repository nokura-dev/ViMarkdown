using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace ViMarkdown;

public static partial class DiagramRenderer
{
    private static bool DrawStructure(DrawingContext context,DiagramDocument document,DiagramRectangle s,Rect bounds)
    {
        void Text(string value,Rect rect)
        {
            using var clip=context.PushClip(rect.Deflate(2));
            using var text=new TextLayout(value,Typography.BodyTypeface,s.FontSize,ShapeColor(s.TextColor),textAlignment:TextAlignment.Center,textWrapping:s.Wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,maxWidth:Math.Max(1,rect.Width-8));
            text.Draw(context,new Point(rect.X+4,rect.Y+Math.Max(4,(rect.Height-text.Height)/2)));
        }
        if(s.Kind=="image")
        {
            var image=document.Assets[s.AssetId!].Bitmap;context.DrawImage(image,new Rect(image.Size),bounds);return true;
        }
        if(DiagramStructure.IsContainer(s))
        {
            var pen = new Pen(ShapeColor(s.StrokeColor), DiagramDocument.DefaultStrokeWidth);
            context.DrawRectangle(DiagramColors.FillFor(s.StrokeColor), pen, bounds);
            if(s.Collapsed){Text("▸ "+s.Text,bounds);return true;}
            if(s.Kind=="container")
            {
                var y=Math.Min(bounds.Bottom,bounds.Top+DiagramStructure.HeaderHeight);context.DrawLine(pen,new Point(bounds.Left,y),new Point(bounds.Right,y));
                Text("▾ "+s.Text,new Rect(bounds.Left,bounds.Top,bounds.Width,Math.Min(DiagramStructure.HeaderHeight,bounds.Height)));return true;
            }
            for(var i=0;i<s.LaneTitles.Count;i++)
            {
                if(s.Kind=="horizontal-lanes")
                {
                    var lane=DiagramStructure.LaneFrame(s,i);
                    context.DrawRectangle(null,pen,lane);context.DrawLine(pen,new Point(bounds.X+DiagramStructure.HeaderWidth,lane.Top),new Point(bounds.X+DiagramStructure.HeaderWidth,lane.Bottom));
                    Text(s.LaneTitles[i],new Rect(lane.X,lane.Y,DiagramStructure.HeaderWidth,lane.Height));
                }
                else
                {
                    var lane=DiagramStructure.LaneFrame(s,i);
                    context.DrawRectangle(null,pen,lane);context.DrawLine(pen,new Point(lane.X,bounds.Y+DiagramStructure.HeaderHeight),new Point(lane.Right,bounds.Y+DiagramStructure.HeaderHeight));
                    Text(s.LaneTitles[i],new Rect(lane.X,lane.Y,lane.Width,DiagramStructure.HeaderHeight));
                }
            }
            return true;
        }
        return false;
    }
}
