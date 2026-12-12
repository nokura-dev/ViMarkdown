using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;

namespace ViMarkdown;

public sealed partial class DiagramEditorWindow
{
    private sealed record ContainerChoice(string? Id,string Name){public override string ToString()=>Name;}
    private readonly StackPanel _structureProperties=new(){Spacing=6};
    private readonly ComboBox _ownerChoice=new(){HorizontalAlignment=HorizontalAlignment.Stretch,PlaceholderText="所属先を選択"};
    private readonly ComboBox _memberLane=new(){HorizontalAlignment=HorizontalAlignment.Stretch};
    private readonly CheckBox _collapsed=new(){Content="内部を折りたたむ"};
    private readonly CheckBox _autoExpand=new(){Content="内部図形に合わせて自動拡張"};
    private readonly NumericUpDown _laneCount=new(){Minimum=1,Maximum=20,Increment=1,FormatString="0",ShowButtonSpinner=false};
    private readonly Button _laneIncrease=new(){Content="＋",Width=32,HorizontalContentAlignment=HorizontalAlignment.Center,Padding=new Thickness(2)};
    private readonly Button _laneDecrease=new(){Content="−",Width=32,HorizontalContentAlignment=HorizontalAlignment.Center,Padding=new Thickness(2)};
    private readonly ComboBox _laneNumber=new(){HorizontalAlignment=HorizontalAlignment.Stretch};
    private readonly TextBox _laneTitle=new(){MaxLength=1000};
    private readonly StackPanel _laneControls=new(){Spacing=5};
    private void BuildStructureProperties(StackPanel parent)
    {
        parent.Children.Add(_structureProperties);
        void Add(StackPanel panel,string label,Control c){panel.Children.Add(new TextBlock{Text=label,Foreground=WorkspaceColors.Muted});panel.Children.Add(c);}
        Add(_structureProperties,"所属コンテナ/スイムレーン",_ownerChoice);Add(_structureProperties,"所属レーン",_memberLane);
        _structureProperties.Children.Add(_collapsed);_structureProperties.Children.Add(_autoExpand);
        _structureProperties.Children.Add(_laneControls);
        var countControls=new Grid { ColumnDefinitions=new ColumnDefinitions("*,Auto,Auto"),ColumnSpacing=3 };
        countControls.Children.Add(_laneCount);
        Grid.SetColumn(_laneIncrease,1);countControls.Children.Add(_laneIncrease);
        Grid.SetColumn(_laneDecrease,2);countControls.Children.Add(_laneDecrease);
        ToolTip.SetTip(_laneIncrease,"レーンを増やす");ToolTip.SetTip(_laneDecrease,"レーンを減らす");
        Avalonia.Automation.AutomationProperties.SetName(_laneIncrease,"レーンを増やす");
        Avalonia.Automation.AutomationProperties.SetName(_laneDecrease,"レーンを減らす");
        _laneIncrease.Click += (_,_)=>{if(_laneCount.Value is {} count && count<20)_laneCount.Value=count+1;};
        _laneDecrease.Click += (_,_)=>{if(_laneCount.Value is {} count && count>1)_laneCount.Value=count-1;};
        Add(_laneControls,"レーン数",countControls);Add(_laneControls,"編集するレーン番号",_laneNumber);Add(_laneControls,"レーン名",_laneTitle);
        _ownerChoice.SelectionChanged += (_,_)=>{if(!_updatingProperties && _ownerChoice.SelectedItem is ContainerChoice choice)_canvas.AssignContainer(choice.Id);};
        _memberLane.SelectionChanged += (_,_)=>{if(!_updatingProperties && _canvas.Selected is {} s && _memberLane.SelectedIndex>=0)_canvas.AssignContainer((_ownerChoice.SelectedItem as ContainerChoice)?.Id,_memberLane.SelectedIndex);};
        _collapsed.IsCheckedChanged += (_,_)=>{if(!_updatingProperties)_canvas.EditSelected(s=>{if(DiagramStructure.IsContainer(s))s.Collapsed=_collapsed.IsChecked==true;});};
        _autoExpand.IsCheckedChanged += (_,_)=>{if(!_updatingProperties)_canvas.EditSelected(s=>s.AutoExpand=_autoExpand.IsChecked==true);};
        _laneCount.ValueChanged += (_,_)=>{if(!_updatingProperties && _laneCount.Value is {} n)_canvas.SetLaneCount((int)n);};
        _laneNumber.SelectionChanged += (_,_)=>{if(!_updatingProperties)RefreshShapeProperties();};
        _laneTitle.TextChanged += (_,_)=>{if(!_updatingProperties && _laneNumber.SelectedItem is int number)_canvas.SetLaneTitle(number-1,_laneTitle.Text ?? "");};
    }
    private void RefreshStructureProperties(DiagramRectangle? s)
    {
        _structureProperties.IsVisible=_canvas.SelectedShapes.Count>0;
        var excluded=DiagramStructure.Closure(_document,_canvas.SelectedShapes.Select(s=>s.Id)).Select(s=>s.Id).ToHashSet();
        var choices=new[]{new ContainerChoice(null,"（未所属）")}.Concat(_document.Shapes.Where(p=>DiagramStructure.IsContainer(p) && !excluded.Contains(p.Id)).Select(p=>new ContainerChoice(p.Id,p.Text.Length>0 ? p.Text : DiagramShapeLibrary.Find(p.Kind)!.Name))).ToArray();
        _ownerChoice.ItemsSource=choices;_ownerChoice.SelectedIndex=s is null ? -1 : Array.FindIndex(choices,c=>c.Id==s.ParentId);
        var membership=s;
        while(membership?.GroupId is {} group)membership=_document.Shapes.FirstOrDefault(p=>p.Id==group);
        if(membership is not null)_ownerChoice.SelectedIndex=Array.FindIndex(choices,c=>c.Id==membership.ParentId);
        var owner=_document.Shapes.FirstOrDefault(p=>p.Id==membership?.ParentId);
        _memberLane.IsVisible=owner?.Kind is "horizontal-lanes" or "vertical-lanes";
        _memberLane.ItemsSource=owner?.LaneTitles;_memberLane.SelectedIndex=membership?.LaneIndex ?? -1;
        _collapsed.IsVisible=_autoExpand.IsVisible=s is not null && DiagramStructure.IsContainer(s);
        _collapsed.IsChecked=s?.Collapsed ?? false;_autoExpand.IsChecked=s?.AutoExpand ?? true;
        _laneControls.IsVisible=s?.Kind is "horizontal-lanes" or "vertical-lanes";
        if(_laneControls.IsVisible && s is not null)
        {
            var number=_laneNumber.SelectedItem is int selected ? selected : 1;
            _laneCount.Value=s.LaneTitles.Count;
            _laneIncrease.IsEnabled=s.LaneTitles.Count<20;_laneDecrease.IsEnabled=s.LaneTitles.Count>1;
            _laneNumber.ItemsSource=Enumerable.Range(1,s.LaneTitles.Count).ToArray();
            var index=Math.Clamp(number-1,0,s.LaneTitles.Count-1);
            _laneNumber.SelectedItem=index+1;_laneTitle.Text=s.LaneTitles[index];
        }
    }
}
