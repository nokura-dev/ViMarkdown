using Avalonia;
using ViMarkdown;
using Avalonia.Headless;

internal static class DiagramStructureChecks
{
    public static void Run(Action<bool,string> check)
    {
        using var fixture=new DiagramTestSession();fixture.Open();var e=fixture.Editor;var canvas=DiagramInteraction.Canvas(e);
        DiagramInteraction.Do(canvas,"AddShape","rectangle",(Point?)new Point(80,100));
        DiagramInteraction.Do(canvas,"AddShape","rectangle",(Point?)new Point(260,100));
        DiagramInteraction.Do(canvas,"SelectAll");DiagramInteraction.Do(canvas,"GroupSelected");var doc=DiagramTestSession.Document(e);
        var group=doc.Shapes.Single(s=>s.Kind=="group");var members=doc.Shapes.Where(s=>s.GroupId==group.Id).ToArray();
        check(members.Length==2,"グループは所属図形を独立管理");
        var oldX=members[0].X;var groupDragStart=DiagramRenderer.ShapeBounds(members[0]).Center;
        DiagramInteraction.Drag(e,groupDragStart,groupDragStart+new Vector(40,40));
        check(members.All(s=>s.Y==140) && members[0].X==oldX+40,"子図形クリックからグループを一括移動");
        var corner=new Point(group.X+group.Width,group.Y+group.Height);
        DiagramInteraction.Drag(e,corner,corner+new Vector(group.Width/2,group.Height/2),Avalonia.Input.RawInputModifiers.Alt);
        check(members.All(s=>Math.Abs(s.Width-150)<.01 && Math.Abs(s.Height-60)<.01),"グループのハンドルで全子図形を拡大");
        var otherX=members[1].X;var center=DiagramRenderer.ShapeBounds(members[0]).Center;
        DiagramInteraction.Drag(e,center,center+new Vector(10,10),Avalonia.Input.RawInputModifiers.Alt);
        check(members[1].X==otherX && members[0].GroupId==group.Id,"Altでグループ解除せず内部だけ編集");
        Select(e,group.Id);var copy=(string)DiagramInteraction.Do(canvas,"CopySelection")!;DiagramInteraction.Do(canvas,"PasteContents",copy);
        var newGroup=doc.Shapes.Last(s=>s.Kind=="group");check(newGroup.Id!=group.Id && doc.Shapes.Count(s=>s.GroupId==newGroup.Id)==2,"グループコピーの階層IDを再対応");
        DiagramInteraction.Do(canvas,"Undo");Select(e,group.Id);DiagramInteraction.Do(canvas,"UngroupSelected");
        check(doc.Shapes.All(s=>s.GroupId is null) && doc.Shapes.Count==2,"グループ解除で内部図形を保持");
        DiagramInteraction.Do(canvas,"AddShape","container",(Point?)new Point(40,40));var outer=doc.Shapes[^1];
        var child=doc.Shapes[0];Select(e,child.Id);DiagramInteraction.Do(canvas,"AssignContainer",outer.Id,0);
        check(child.ParentId==outer.Id && child.Y>=outer.Y+DiagramStructure.HeaderHeight+DiagramStructure.ContentPadding,"コンテナへ追加し見出し下に配置");
        DiagramInteraction.Do(canvas,"AddShape","container",(Point?)new Point(60,60));var inner=doc.Shapes[^1];
        Select(e,inner.Id);DiagramInteraction.Do(canvas,"AssignContainer",outer.Id,0);
        Select(e,child.Id);DiagramInteraction.Do(canvas,"AssignContainer",inner.Id,0);
        check(DiagramStructure.Ancestors(doc,child).Contains(outer.Id),"入れ子コンテナの祖先を管理");
        Select(e,outer.Id);DiagramInteraction.Do(canvas,"AssignContainer",inner.Id,0);check(outer.ParentId is null,"循環する所属変更を拒否");
        var movedShapes = new[] { outer, inner, child };
        var startingPositions = movedShapes.Select(s => new Point(s.X, s.Y)).ToArray();
        Select(e, outer.Id);
        DiagramInteraction.Do(canvas, "NudgeSelection", 1d, 0d);
        DiagramInteraction.Do(canvas, "NudgeSelection", 0d, 1d);
        check(movedShapes.Select(s => new Point(s.X, s.Y))
            .SequenceEqual(startingPositions.Select(p => p + new Vector(DiagramStructure.Grid, DiagramStructure.Grid))),
            "入れ子コンテナの矢印移動に全階層が1グリッドずつ追従");
        Select(e,child.Id);DiagramInteraction.Do(canvas,"EditSelected",(Action<DiagramRectangle>)(s=>{s.X=inner.X+inner.Width;s.Y=inner.Y+inner.Height;}));
        check(DiagramRenderer.ShapeBounds(inner).Contains(DiagramRenderer.VisualBounds(child)) && DiagramRenderer.ShapeBounds(outer).Contains(DiagramRenderer.VisualBounds(inner)),"内部の移動で入れ子の親まで自動拡張");
        inner.Collapsed=true;check(!DiagramStructure.Visible(doc,child),"折りたたみで内部を非表示");
        var line=new DiagramConnector{Start=new(){ShapeId=child.Id},End=new(){X=600,Y=400}};doc.Connectors.Add(line);
        var endpoint=DiagramConnectorGeometry.Endpoints(doc,line).Start;
        check(DiagramStructure.DisplayBounds(inner).Inflate(1).Contains(endpoint),"内部への線を折りたたみ領域の外枠へ接続");
        inner.Collapsed=false;Select(e,child.Id);DiagramInteraction.Do(canvas,"AssignContainer",null,0);check(child.ParentId is null,"コンテナから除外");
        DiagramInteraction.Do(canvas,"AddShape","horizontal-lanes",(Point?)new Point(40,100));var lanes=doc.Shapes[^1];
        DiagramInteraction.Do(canvas,"SetLaneCount",4);DiagramInteraction.Do(canvas,"SetLaneTitle",3,"担当D");
        Select(e,child.Id);DiagramInteraction.Do(canvas,"AssignContainer",lanes.Id,3);
        check(child.LaneIndex==3 && lanes.LaneTitles[3]=="担当D","レーン名と所属を保持");
        Select(e,lanes.Id);DiagramInteraction.Do(canvas,"SetLaneCount",2);check(child.LaneIndex==1,"レーン削減時に所属を有効範囲へ移す");
        check(DiagramDocument.FromJson(doc.ToJson()).Shapes.Single(s=>s.Id==lanes.Id).LaneTitles.Count==2,"階層・レーンのJSON往復");
        var bad=DiagramDocument.FromJson(doc.ToJson());bad.Shapes[0].ParentId=bad.Shapes[0].Id;
        check(DiagramTestSession.Rejects(()=>bad.ToJson()),"不正・循環所属を拒否");
        bad=DiagramDocument.FromJson(doc.ToJson());bad.Shapes.First(s=>s.Kind=="container").LaneTitles=null!;
        check(DiagramTestSession.Rejects(()=>bad.ToJson()),"親領域の不正データも例外を漏らさず拒否");
        foreach(var horizontal in new[]{true,false})
        {
            var lanesDoc=new DiagramDocument();
            var lane=new DiagramRectangle{Id="lanes",Kind=horizontal ? "horizontal-lanes" : "vertical-lanes",X=0,Y=0,Width=horizontal ? 200 : 420,Height=horizontal ? 420 : 180};
            lanesDoc.Shapes.Add(lane);
            for(var n=0;n<3;n++)lanesDoc.Shapes.Add(new(){Id="member"+n,ParentId=lane.Id,LaneIndex=n,X=horizontal ? 80 : 20+n*140,Y=horizontal ? 20+n*140 : 60});
            DiagramInteraction.Do(canvas,"ReplaceContents",lanesDoc);
            check(lane.X==0 && lane.Y==0 && lane.Width==(horizontal ? 200 : 420) && lane.Height==(horizontal ? 420 : 180),"余白20の既存レーンを不要に拡張しない: "+horizontal);
            Select(e,"member0");
            DiagramInteraction.Do(canvas,"EditSelected",(Action<DiagramRectangle>)(shape=>{if(horizontal)shape.Height=200;else shape.Width=200;}));
            var actual=DiagramTestSession.Document(e);
            foreach(var member in actual.Shapes.Where(shape=>shape.ParentId==lane.Id))
            {
                var frame=DiagramStructure.LaneFrame(lane,member.LaneIndex);
                check(horizontal ? Math.Abs(member.Y-frame.Top-20)<.001 && Math.Abs(frame.Bottom-member.Y-member.Height-20)<.001 : Math.Abs(member.X-frame.Left-20)<.001 && Math.Abs(frame.Right-member.X-member.Width-20)<.001,"最初のレーン拡大後も各レーンの両側余白20: "+horizontal+"/"+member.LaneIndex);
            }
            check(new[]{lane.X,lane.Y,lane.Width,lane.Height}.Concat(lane.LaneSizes).All(value=>Math.Abs(value/20-Math.Round(value/20))<.000001),"外枠とレーン境界が20刻み: "+horizontal);
            var stable=actual.ToJson();DiagramInteraction.Do(canvas,"NormalizeStructures");DiagramInteraction.Do(canvas,"NormalizeStructures");
            check(actual.ToJson()==stable,"反復補正で余白・領域が増え続けない: "+horizontal);
            var roundTrip=DiagramDocument.FromJson(stable).Shapes.Single(shape=>shape.Id==lane.Id);
            check(roundTrip.LaneSizes.SequenceEqual(lane.LaneSizes),"不均等なレーン寸法をJSONで保持: "+horizontal);
        }
        foreach(var horizontal in new[]{true,false})
        {
            var lane=new DiagramRectangle{Id="resize-lanes",Kind=horizontal ? "horizontal-lanes" : "vertical-lanes",X=40,Y=40,Width=horizontal ? 450 : 600,Height=horizontal ? 600 : 450,LaneSizes=[340,130,130]};
            var diagram=new DiagramDocument{Shapes=[lane]};
            var positions=new[]{new Point(100,80),new Point(250,220),new Point(100,392),new Point(100,522)};
            for(var n=0;n<4;n++)diagram.Shapes.Add(new(){Id="fixed"+n,ParentId=lane.Id,LaneIndex=Math.Max(0,n-1),X=horizontal ? positions[n].X : positions[n].Y,Y=horizontal ? positions[n].Y : positions[n].X});
            diagram.Connectors.Add(new(){Start=new(){ShapeId="fixed0"},End=new(){ShapeId="fixed1"},Waypoints=[new(){X=210,Y=180}]});
            DiagramInteraction.Do(canvas,"ReplaceContents",diagram);DiagramTestSession.Pump();Select(e,lane.Id);
            var beforeResize=DiagramTestSession.Document(e).ToJson();
            var shapeStates=diagram.Shapes.Skip(1).Select(shape=>(shape.Id,shape.X,shape.Y,shape.Width,shape.Height,shape.LaneIndex)).ToArray();
            Avalonia.Point EditorPoint(Point world)
            {
                var zoom=DiagramInteraction.Get<double>(canvas,"Zoom");var pan=DiagramInteraction.Get<Vector>(canvas,"Pan");
                return canvas.TranslatePoint(new Point(world.X*zoom+pan.X,world.Y*zoom+pan.Y),e)!.Value;
            }
            var laneCorner=new Point(lane.X+lane.Width,lane.Y+lane.Height);
            e.MouseDown(EditorPoint(laneCorner),Avalonia.Input.MouseButton.Left,Avalonia.Input.RawInputModifiers.Alt);
            foreach(var amount in new[]{30,90,180,45})
            {
                e.MouseMove(EditorPoint(laneCorner-new Vector(amount,amount)),Avalonia.Input.RawInputModifiers.LeftMouseButton|Avalonia.Input.RawInputModifiers.Alt);DiagramTestSession.Pump();
                check(diagram.Shapes.Skip(1).Select(shape=>(shape.Id,shape.X,shape.Y,shape.Width,shape.Height,shape.LaneIndex)).SequenceEqual(shapeStates),"連続ドラッグでも図形の位置・寸法・所属レーンを維持: "+horizontal+"/"+amount);
                foreach(var member in diagram.Shapes.Skip(1))
                {
                    var frame=DiagramStructure.LaneFrame(lane,member.LaneIndex);
                    check(horizontal ? member.Y>=frame.Top+20-.001 && member.Y+member.Height<=frame.Bottom-20+.001 : member.X>=frame.Left+20-.001 && member.X+member.Width<=frame.Right-20+.001,"縮小中も所属レーンの余白を確保: "+horizontal+"/"+member.Id);
                }
                check(diagram.Connectors[0].Waypoints[0].X==210 && diagram.Connectors[0].Waypoints[0].Y==180,"レーン縮小で内部線の手動経路を移動しない: "+horizontal);
            }
            e.MouseUp(EditorPoint(laneCorner-new Vector(45,45)),Avalonia.Input.MouseButton.Left,Avalonia.Input.RawInputModifiers.Alt);DiagramTestSession.Pump();
            DiagramInteraction.Do(canvas,"Undo");check(DiagramTestSession.Document(e).ToJson()==beforeResize,"レーン全体の連続リサイズを1回でUndo: "+horizontal);
        }
        foreach(var horizontal in new[]{true,false})
        {
            var owner=new DiagramRectangle{Id="policy-lanes",Kind=horizontal ? "horizontal-lanes" : "vertical-lanes",X=40,Y=40,Width=600,Height=600};
            var policy=new DiagramDocument{Shapes=[owner,new(){Id="policy-a",ParentId=owner.Id,LaneIndex=0,X=100,Y=100},new(){Id="policy-b",ParentId=owner.Id,LaneIndex=1,X=260,Y=260}]};
            DiagramInteraction.Do(canvas,"ReplaceContents",policy);DiagramTestSession.Pump();Select(e,"policy-a","policy-b");
            var unchanged=DiagramTestSession.Document(e).ToJson();var history=DiagramTestSession.Field<System.Collections.ICollection>(canvas,"_undo").Count;
            check((bool)DiagramInteraction.Do(canvas,"HasCrossLaneSelection")!,"同じスイムレーン内の異なる所属を検出: "+horizontal);
            DiagramInteraction.Do(canvas,"NudgeSelection",10d,10d);
            check(DiagramTestSession.Document(e).ToJson()==unchanged && DiagramTestSession.Field<System.Collections.ICollection>(canvas,"_undo").Count==history,"異なるレーンのキー移動で内容・履歴を変更しない: "+horizontal);
            check(DiagramTestSession.Field<Avalonia.Controls.TextBlock>(e,"_status").Text=="異なるレーン・スイムレーン・コンテナに属する図形はまとめて移動できません","抑制理由を表示: "+horizontal);
            var zoom=DiagramInteraction.Get<double>(canvas,"Zoom");var pan=DiagramInteraction.Get<Vector>(canvas,"Pan");
            var start=new Point(140,140);var end=start+new Vector(20,20);
            DiagramInteraction.Drag(e,new Point(start.X*zoom+pan.X,start.Y*zoom+pan.Y),new Point(end.X*zoom+pan.X,end.Y*zoom+pan.Y),Avalonia.Input.RawInputModifiers.Alt);
            check(DiagramTestSession.Document(e).ToJson()==unchanged && DiagramInteraction.Get<int>(canvas,"SelectionCount")==2,"実ドラッグを抑制して複数選択は保持: "+horizontal);
            check(DiagramDocument.FromJson((string)DiagramInteraction.Do(canvas,"CopySelection")!).Shapes.Count==2,"異なるレーンのコピーを維持: "+horizontal);
            Select(e,owner.Id);check(!(bool)DiagramInteraction.Do(canvas,"HasCrossLaneSelection")!,"スイムレーン全体の移動は許可: "+horizontal);
            Select(e,"policy-a");check(!(bool)DiagramInteraction.Do(canvas,"HasCrossLaneSelection")!,"単一レーンの移動は許可: "+horizontal);
            var nested=new DiagramRectangle{Id="policy-nested",Kind="container",ParentId=owner.Id,LaneIndex=0,X=100,Y=100};
            policy.Shapes.Add(nested);policy.Shapes.Add(new(){Id="policy-inner",ParentId=nested.Id,X=112,Y=144});
            Select(e,"policy-inner","policy-b");check((bool)DiagramInteraction.Do(canvas,"HasCrossLaneSelection")!,"入れ子内部の図形も上位のレーン所属で判定: "+horizontal);
            var other=new DiagramRectangle{Id="other-lanes",Kind=owner.Kind,X=700,Y=40,Width=600,Height=600};policy.Shapes.Add(other);
            policy.Shapes.Add(new(){Id="other-member",ParentId=other.Id,LaneIndex=2,X=1100,Y=440});
            Select(e,"policy-a","other-member");check((bool)DiagramInteraction.Do(canvas,"HasCrossLaneSelection")!,"別のスイムレーン同士の一括移動も抑制: "+horizontal);
            var otherContainer=new DiagramRectangle{Id="other-container",Kind="container",X=700,Y=700,Width=300,Height=300};policy.Shapes.Add(otherContainer);
            policy.Shapes.Add(new(){Id="other-inner",ParentId=otherContainer.Id,X=760,Y=760});
            Select(e,"policy-inner","other-inner");check((bool)DiagramInteraction.Do(canvas,"HasCrossLaneSelection")!,"別コンテナの内部図形を抑制: "+horizontal);
            Select(e,"policy-a","other-inner");check((bool)DiagramInteraction.Do(canvas,"HasCrossLaneSelection")!,"スイムレーンとコンテナにまたがる選択を抑制: "+horizontal);
            Select(e,"policy-inner");check(!(bool)DiagramInteraction.Do(canvas,"HasCrossLaneSelection")!,"入れ子の単一図形を誤って抑制しない: "+horizontal);
            Select(e,owner.Id,other.Id,otherContainer.Id);check(!(bool)DiagramInteraction.Do(canvas,"HasCrossLaneSelection")!,"親領域を丸ごと選択した移動は維持: "+horizontal);
        }
    }
    public static void Select(DiagramEditorWindow editor,params string[] ids)
    {
        var canvas=DiagramInteraction.Canvas(editor);var selected=DiagramTestSession.Field<HashSet<string>>(canvas,"_selected");selected.Clear();selected.UnionWith(ids);DiagramInteraction.Do(canvas,"NotifySelection");
    }
}
