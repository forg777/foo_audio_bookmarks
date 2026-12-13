using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading;
class Mark {
 public string id=Guid.NewGuid().ToString("N"),name="",title="",artist="",note="",group="未分类",path="";
 public int sub;
 public long ms;
 public string date=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
 public string Stamp {get{return Format(ms);}}
 public static string Format(long n){return (n/60000).ToString("00")+":"+((n/1000)%60).ToString("00")+"."+(n%1000).ToString("000");}
 public static long Parse(string t){
 var m=Regex.Match(t.Trim(),@"^(\d{1,7}):([0-5]\d)(?:\.(\d{1,3}))?$");
 if(!m.Success)throw new Exception("时间格式请用 分:秒.毫秒，例如 01:23.456");
 return long.Parse(m.Groups[1].Value)*60000+long.Parse(m.Groups[2].Value)*1000+long.Parse(m.Groups[3].Value.PadRight(3,'0'));
 }
 public void Check(){
 if(!Regex.IsMatch(path??"",@"^[a-zA-Z]:\\[^<>""|?*:\x00-\x1f]+\.(mp3|wav|wave|flac|ape|m4a|aac|ogg|opus|wv|wma|aif|aiff|alac|dsf|dff|tak|tta|cue|mp4|mka|mpc|ac3|dts)$",RegexOptions.IgnoreCase)||sub<0||ms<0||ms>599999999999)throw new Exception("仅支持本地音频绝对路径和有效时间点。\n"+path);
 if(String.IsNullOrWhiteSpace(title))title=Path.GetFileNameWithoutExtension(path);
 if(String.IsNullOrWhiteSpace(name))name=title;
 if(String.IsNullOrWhiteSpace(group))group="未分类";
 if(String.IsNullOrWhiteSpace(id))id=Guid.NewGuid().ToString("N");
 }
}
static class AudioTags {
 static readonly string probe=Environment.GetEnvironmentVariable("AUDIOMARKS_FFPROBE")??System.Configuration.ConfigurationManager.AppSettings["ffprobe"]??"";
 public static string Value(string json,string key){
  // WAV can have a legacy RIFF INFO entry and a Unicode ID3 entry with the same key.
  string value="";
  foreach(Match m in Regex.Matches(json,"\""+key+"\"\\s*:\\s*(\"(?:\\\\.|[^\"\\\\])*\")",RegexOptions.IgnoreCase)){
   string v=Data.js.Deserialize<string>(m.Groups[1].Value).Trim();
   if(v!=""&&v.IndexOf('\uFFFD')<0)value=v;
  }
  return value;
 }
 public static void Read(Mark b,bool useDefaultName){
  b.Check();
  string title="",artist="";
  if(b.sub==0&&Regex.IsMatch(probe,@"^[A-Za-z]:\\")&&File.Exists(probe)&&File.Exists(b.path)){
   try{
    var psi=new ProcessStartInfo(probe,"-v quiet -protocol_whitelist file -show_entries format_tags=title,artist -of json -i \""+b.path+"\""){
     UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,StandardOutputEncoding=Encoding.UTF8
    };
    using(var pr=Process.Start(psi)){
     var read=pr.StandardOutput.ReadToEndAsync();
     if(!pr.WaitForExit(5000)){pr.Kill();}
     else if(pr.ExitCode==0){var json=read.Result;title=Value(json,"title");artist=Value(json,"artist");}
    }
   }catch(System.ComponentModel.Win32Exception){}catch(IOException){}
  }
  b.title=title==""?Path.GetFileNameWithoutExtension(b.path):title;
  if(useDefaultName)b.name=b.title;
  if(artist!="")b.artist=artist;
 }
}
class GroupBoxSearch:ComboBox {
 readonly string[] names;
 bool updating;
 public GroupBoxSearch(List<string> groups){
  names=groups.ToArray();Items.AddRange(names);MaxDropDownItems=8;
  DropDownStyle=ComboBoxStyle.DropDown;AutoCompleteMode=AutoCompleteMode.None;
 }
 public static string[] Matches(string[] names,string term){
  term=term.Trim();
  return names.Where(x=>x.IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0)
   .OrderByDescending(x=>x.StartsWith(term,StringComparison.OrdinalIgnoreCase)).ToArray();
 }
 protected override void OnTextUpdate(EventArgs e){
  base.OnTextUpdate(e);
  if(updating||!IsHandleCreated)return;
  BeginInvoke((Action)(()=>{if(!IsDisposed&&Focused)Filter();}));
 }
 public void Filter(){
  if(updating)return;
  updating=true;
  var query=Text;var caret=SelectionStart;var length=SelectionLength;
  var result=Matches(names,query);
  try{
   BeginUpdate();try{Items.Clear();Items.AddRange(result);}finally{EndUpdate();}
   if(IsHandleCreated&&Visible&&Focused)DroppedDown=result.Length>0;
   SelectedIndex=-1;Text=query;Select(caret,length);
  }finally{updating=false;}
 }
 protected override void OnLeave(EventArgs e){
  if(!updating&&Items.Count!=names.Length){
   updating=true;string query=Text;
   try{Items.Clear();Items.AddRange(names);Text=query;}finally{updating=false;}
  }
  base.OnLeave(e);
 }
}
class Book {
 public string format="AudioMarks/1";
 public List<string> groups=new List<string>{"未分类"};
 public List<Mark> items=new List<Mark>();
 public void Normalize(){
 if(groups==null||items==null||groups.Any(String.IsNullOrWhiteSpace)||groups.Distinct().Count()!=groups.Count)throw new Exception("无效分组");
 var ids=new HashSet<string>();
 foreach(var b in items){b.Check();if(!ids.Add(b.id))throw new Exception("书签 ID 重复");if(!groups.Contains(b.group))groups.Add(b.group);}
 if(!groups.Contains("未分类"))groups.Add("未分类");
 var rank=groups.Select((x,i)=>new{x,i}).ToDictionary(x=>x.x,x=>x.i);
 items=items.OrderBy(x=>rank[x.group]).ToList();
 }
 public void Move(List<Mark> list,string g,Mark before){
 if(list.Contains(before))return;
 items.RemoveAll(list.Contains);
 foreach(var b in list)b.group=g;
 int i=before==null?items.Count:items.IndexOf(before);
 items.InsertRange(i,list);Normalize();
 }
 public static Book Read(string text){
 if(text.TrimStart().StartsWith("[")){
 var a=Data.js.Deserialize<List<Dictionary<string,string>>>(text);var b=new Book();
 foreach(var x in a){
 string p=x["path"];if(p.StartsWith("file://",StringComparison.OrdinalIgnoreCase))p=p.Substring(7);
 string c; x.TryGetValue("comment",out c);
 var m=new Mark{path=p,note=c??"",group="Vital 导入",sub=int.Parse(x["subsong"]),ms=(long)Math.Round(decimal.Parse(x["time"],CultureInfo.InvariantCulture)*1000,MidpointRounding.AwayFromZero)};
 string guid;if(x.TryGetValue("guid_bm",out guid))m.id=guid;
 AudioTags.Read(m,true);
 b.items.Add(m);
 } b.Normalize();return b;
 }
 var d=Data.js.Deserialize<Dictionary<string,object>>(text);
 if(d==null||!d.ContainsKey("format")||(string)d["format"]!="AudioMarks/1"||!d.ContainsKey("items")||!d.ContainsKey("groups"))throw new Exception("请选择音频书签 JSON 或 Vital Bookmarks 的 DAT 文件");
 var r=Data.js.Deserialize<Book>(text);r.Normalize();return r;
 }
}
class Options {
 public bool enabled=true,global=false;
 public int[] keys=Defaults();
 public static string[] labels={"快速添加","添加并编辑","显示管理器","播放选中书签","编辑书签","删除书签","搜索","新建分组","上移","下移","撤销"};
 public static int[] Defaults(){return new[]{(int)(Keys.Control|Keys.B),(int)(Keys.Control|Keys.Shift|Keys.B),(int)(Keys.Control|Keys.Alt|Keys.B),13,113,46,(int)(Keys.Control|Keys.F),(int)(Keys.Control|Keys.G),(int)(Keys.Control|Keys.Up),(int)(Keys.Control|Keys.Down),(int)(Keys.Control|Keys.Z)};}
}
static class Data {
 public static readonly string exe=AppDomain.CurrentDomain.BaseDirectory;
 public static readonly bool native=File.Exists(exe+"foo_audio_bookmarks.dll");
 public static readonly string home=native?Path.GetFullPath(Path.Combine(exe,@"..\..\AudioMarks"))+"\\":exe, root=Path.GetFullPath(Path.Combine(home,@"..\..")),db=home+"书签.json",cfg=home+"设置.json",ipc=home+@"通信\",bar=Path.Combine(root,@"themes\foobox\js_panels\bottombar.js");
 public static JavaScriptSerializer js=new JavaScriptSerializer{MaxJsonLength=32000000,RecursionLimit=32};
 public static string Json(object x){return js.Serialize(x);}
 public static void MigrateLegacy(){
  if(!native)return;
  string old=Path.Combine(root,@"额外组件\音频书签");
  foreach(string dest in new[]{db,cfg}){
   string source=Path.Combine(old,Path.GetFileName(dest));
   if(File.Exists(dest)||!File.Exists(source))continue;
   string json=File.ReadAllText(source);
   if(dest==db)Book.Read(json);
   else {var options=js.Deserialize<Options>(json);if(options==null||options.keys==null||options.keys.Length!=Options.labels.Length)continue;}
   string temp=dest+"."+Guid.NewGuid().ToString("N")+".tmp";
   File.WriteAllText(temp,json,new UTF8Encoding(false));File.Move(temp,dest);
  }
 }
 public static void Save(string path,string text){
 if(!new[]{".json",".txt",".js"}.Contains(Path.GetExtension(path).ToLowerInvariant()))throw new Exception("拒绝写入非数据文件");
 string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
 File.WriteAllText(temp,text,new UTF8Encoding(false));
 if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
 }
 public static string hook="\r\n// AudioMarks 1 begin\r\ntry { include(fb.FoobarPath + '额外组件\\\\音频书签\\\\bridge.js'); } catch (err) { console.log('音频书签: ' + err); }\r\n// AudioMarks 1 end\r\n";
 public static bool Linked(){return File.Exists(bar)&&File.ReadAllText(bar).Contains(hook);}
 public static void Link(bool add){
 var raw=File.ReadAllBytes(bar);
 var enc=new UTF8Encoding(false,true);string s=enc.GetString(raw);
 if(add){
 if(s.Contains(hook))return;
 if(s.Contains("AudioMarks 1 begin"))throw new Exception("已有不同版本的连接，请先核对脚本。");
 if(!File.Exists(home+"bridge.js"))throw new Exception("找不到 bridge.js");
 File.Copy(bar,home+"bottombar-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".bak",false);
 s+=hook;
 }else{if(!s.Contains(hook))throw new Exception("没有找到完整的连接代码。");s=s.Replace(hook,"");}
 if(!raw.SequenceEqual(File.ReadAllBytes(bar)))throw new Exception("文件已变化，操作取消");
 Save(bar,s);
 }
}

class UI:Form {

 public UI(){Font=new Font("Microsoft YaHei UI",9F);BackColor=Color.White;ForeColor=SystemColors.WindowText;StartPosition=FormStartPosition.CenterParent;AutoScaleMode=AutoScaleMode.None;}
 protected override void OnLoad(EventArgs e){
  using(var g=CreateGraphics()){
   float ratio=g.DpiX/96f;
   if(Math.Abs(ratio-1f)>.01f)Scale(new SizeF(ratio,ratio));
  }
  base.OnLoad(e);
 }
 public static Button Btn(string name,Action act){
 var b=new Button{Text=name,Size=new Size(name.Length>2?96:75,27),FlatStyle=FlatStyle.System,UseVisualStyleBackColor=true};
 b.Click+=(s,e)=>Safe(act);return b;
 }
 public static void Safe(Action f){try{f();}catch(Exception e){MessageBox.Show(e.Message,"音频书签",MessageBoxButtons.OK,MessageBoxIcon.Warning);}}
 public static bool Ask(string t){return MessageBox.Show(t,"音频书签",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes;}
 public static string[] Fields(string caption,string[] labels,string[] values,List<string> groups=null){
 using(var f=new UI{Text=caption,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,ClientSize=new Size(590,labels.Length*43+61)}){
 var inputs=new List<Control>();int y=16;
 for(int i=0;i<labels.Length;i++){
 f.Controls.Add(new Label{Text=labels[i],Left=17,Top=y+3,Width=108,Height=29});
 Control c;
 if(labels[i]=="分组"&&groups!=null){c=new GroupBoxSearch(groups);}
 else c=new TextBox();
 c.SetBounds(130,y,438,30);c.Text=values[i];f.Controls.Add(c);inputs.Add(c);y+=43;
 }
 var ok=Btn("保存",()=>f.DialogResult=DialogResult.OK);ok.Location=new Point(409,y);
 var cancel=Btn("取消",()=>f.DialogResult=DialogResult.Cancel);cancel.Location=new Point(493,y);
 f.Controls.AddRange(new Control[]{ok,cancel});f.AcceptButton=ok;f.CancelButton=cancel;
 return f.ShowDialog()==DialogResult.OK?inputs.Select(c=>c.Text.Trim()).ToArray():null;
 }}
}
class MainUI:UI {
 Book book=new Book();Options opt=new Options();
 List<string> undo=new List<string>();
 TextBox search=new TextBox{Width=190,Margin=new Padding(8,9,5,5)};
 ComboBox sort=new ComboBox{Width=122,DropDownStyle=ComboBoxStyle.DropDownList,Margin=new Padding(3,9,5,5)};
 Label status=new Label{Dock=DockStyle.Bottom,Height=25,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true,Padding=new Padding(8,0,0,0),BackColor=SystemColors.Control,ForeColor=SystemColors.GrayText};
 DataGridView grid=new DataGridView{Dock=DockStyle.Fill,AllowUserToAddRows=false,AllowUserToDeleteRows=false,AllowUserToResizeRows=false,RowHeadersVisible=false,SelectionMode=DataGridViewSelectionMode.FullRowSelect,ReadOnly=true,MultiSelect=true,AllowDrop=true,BackgroundColor=Color.White,BorderStyle=BorderStyle.None,EnableHeadersVisualStyles=false,CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal,GridColor=Color.FromArgb(235,235,235),ColumnHeadersHeight=34};
 HashSet<string> closed=new HashSet<string>();bool manual{get{return search.Text.Trim()==""&&sort.SelectedIndex==0;}}
 string pending="",action="",lastMessage="";long sent;bool linkedHot=false;int drop=-1;Point start;int drag=-1;
 protected override void OnFormClosing(FormClosingEventArgs e){if(pending!="")Safe(Finish);base.OnFormClosing(e);}
 static long Now(){return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();}
 readonly Process player;
 [DllImport("user32.dll")]static extern IntPtr GetLastActivePopup(IntPtr owner);
 [DllImport("user32.dll")]static extern bool PostMessage(IntPtr hwnd,uint msg,IntPtr w,IntPtr l);
 [DllImport("user32.dll")]static extern bool IsWindowEnabled(IntPtr hwnd);
 // Unwind modal dialogs before closing the owner. Never commit unfinished edits.
 void CloseWithPlayer(){
  if(IsWindowEnabled(Handle)){Close();return;}
  IntPtr popup=GetLastActivePopup(Handle);
  int pid;
  if(popup!=Handle && popup!=IntPtr.Zero && GetWindowThreadProcessId(popup,out pid)!=0 && pid==myPid)
   PostMessage(popup,0x0010,IntPtr.Zero,IntPtr.Zero);
 }
 public MainUI(Process owner=null){
 player=owner;
 Text="音频书签";StartPosition=FormStartPosition.CenterScreen;ClientSize=new Size(830,446);MinimumSize=new Size(520,280);KeyPreview=true;
 Directory.CreateDirectory(Data.ipc);Data.MigrateLegacy();
 if(File.Exists(Data.db))book=Book.Read(File.ReadAllText(Data.db));
 if(File.Exists(Data.cfg))opt=Data.js.Deserialize<Options>(File.ReadAllText(Data.cfg));
 sort.Items.AddRange(new[]{"手动顺序","按歌曲标题","按艺术家","按添加时间","按时间点"});sort.SelectedIndex=0;
 var head=new ToolStrip{GripStyle=ToolStripGripStyle.Hidden,RenderMode=ToolStripRenderMode.System,Font=Font,BackColor=SystemColors.Control,Padding=new Padding(3,2,5,2),CanOverflow=true};
 var more=new ToolStripDropDownButton("更多");
 var order=new ToolStripDropDownButton("排序");
 var columns=new ToolStripMenuItem("显示列");
 Action<string,Action> command=(n,a)=>more.DropDownItems.Add(n,null,(s,e)=>Safe(a));
 command("编辑书签…",Edit);command("移至分组…",MoveTo);command("撤销",Undo);
 more.DropDownItems.Add(new ToolStripSeparator());command("导入…",Import);command("导出…",Export);command("更换盘符…",DriveDialog);
 more.DropDownItems.Add(new ToolStripSeparator());more.DropDownItems.Add(columns);command("快捷键…",Settings);command(Data.native?"检查连接":"连接…",Connect);
 for(int i=0;i<sort.Items.Count;i++){
  int mode=i;var mi=new ToolStripMenuItem(sort.Items[i].ToString()){Checked=i==0};
  mi.Click+=(s,e)=>{sort.SelectedIndex=mode;foreach(ToolStripMenuItem item in order.DropDownItems)item.Checked=item==mi;grid.Focus();};
  order.DropDownItems.Add(mi);
 }
 head.Items.Add("添加书签",null,(s,e)=>Safe(()=>Send("edit")));
 head.Items.Add("新建分组",null,(s,e)=>Safe(()=>Group(null)));
 head.Items.Add(new ToolStripSeparator());head.Items.Add(order);head.Items.Add(more);
 search.BorderStyle=BorderStyle.FixedSingle;search.Font=Font;search.Margin=Padding.Empty;
 var box=new ToolStripControlHost(search){AutoSize=false,Alignment=ToolStripItemAlignment.Right,Width=160,Height=search.PreferredHeight,Margin=new Padding(3,2,1,2)};
 head.Items.Add(box);head.Items.Add(new ToolStripLabel("搜索"){Alignment=ToolStripItemAlignment.Right});
 Controls.Add(grid);Controls.Add(head);Controls.Add(status);
 grid.EnableHeadersVisualStyles=true;grid.CellBorderStyle=DataGridViewCellBorderStyle.None;
 grid.DefaultCellStyle.ForeColor=SystemColors.WindowText;grid.DefaultCellStyle.SelectionBackColor=Color.FromArgb(214,229,244);grid.DefaultCellStyle.SelectionForeColor=Color.Black;
 grid.DefaultCellStyle.Padding=new Padding(4,0,0,0);
 grid.ColumnHeadersHeight=Font.Height+10;grid.RowTemplate.Height=Font.Height+7;
 grid.ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
 string[] cols={"书签名称","时间点","歌曲标题","艺术家","备注","文件路径"};
 int[] widths={193,93,176,136,180,320};
 for(int i=0;i<cols.Length;i++){
  grid.Columns.Add("c"+i,cols[i]);var col=grid.Columns[i];col.SortMode=DataGridViewColumnSortMode.NotSortable;
  col.AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill;col.FillWeight=widths[i];col.MinimumWidth=i==1?TextRenderer.MeasureText("000:00.000",Font).Width+14:64;
  col.Visible=i!=5;
  if(i>0){var toggle=new ToolStripMenuItem(cols[i]){Checked=col.Visible,CheckOnClick=true};toggle.CheckedChanged+=(s,e)=>col.Visible=toggle.Checked;columns.DropDownItems.Add(toggle);}
 }
 grid.Columns[1].DefaultCellStyle.Alignment=DataGridViewContentAlignment.MiddleCenter;
 grid.Columns[1].HeaderCell.Style.Alignment=DataGridViewContentAlignment.MiddleCenter;
 Shown+=(s,e)=>{using(var g=CreateGraphics()){box.Width=(int)(160*g.DpiX/96);box.Height=search.PreferredHeight;}grid.Focus();};
 search.TextChanged+=(s,e)=>RefreshRows(null);sort.SelectedIndexChanged+=(s,e)=>RefreshRows(null);
 grid.CellDoubleClick+=(s,e)=>{if(e.RowIndex>=0)Safe(Play);};
 grid.CellMouseDown+=(s,e)=>{if(e.RowIndex>=0&&e.Button==MouseButtons.Right){if(!grid.Rows[e.RowIndex].Selected){grid.ClearSelection();grid.CurrentCell=grid[0,e.RowIndex];grid.Rows[e.RowIndex].Selected=true;}}};
 var menu=new ContextMenuStrip{RenderMode=ToolStripRenderMode.System,Font=Font};
 Action<string,Action> add=(n,a)=>menu.Items.Add(n,null,(s,e)=>Safe(a));
 add("播放 / 展开分组",Play);add("编辑 / 重命名组",Edit);add("移至分组末尾…",MoveTo);add("上移",()=>Shift(-1));add("下移",()=>Shift(1));add("删除 / 解散分组",Remove);add("全部展开",()=>{closed.Clear();RefreshRows(null);});
 menu.Items.Add(new ToolStripSeparator());add("添加书签…",()=>Send("edit"));add("新建分组…",()=>Group(null));add("撤销",Undo);
 grid.ContextMenuStrip=menu;
 grid.MouseDown+=Down;grid.MouseMove+=MoveMouse;grid.DragOver+=Over;grid.DragDrop+=Drop;grid.DragLeave+=(s,e)=>{drop=-1;grid.Invalidate();};
 grid.Paint+=(s,e)=>{if(drop>=0&&grid.RowCount>0){var r=grid.GetRowDisplayRectangle(Math.Min(drop,grid.RowCount-1),false);int y=drop==grid.RowCount?r.Bottom-2:r.Top;using(var p=new Pen(SystemColors.Highlight,3))e.Graphics.DrawLine(p,0,y,grid.Width,y);}};
 var timer=new System.Windows.Forms.Timer{Interval=75};timer.Tick+=(s,e)=>Safe(Tick);timer.Start();
 FormClosed+=(s,e)=>{timer.Stop();timer.Dispose();Unreg();};
 RefreshRows(null);Shown+=(s,e)=>Safe(()=>Send("ping"));
 }
 void Note(string s){lastMessage=s;status.Text="共 "+book.items.Count+" 条   ·   "+s;}
 void RefreshRows(object focus){
 grid.SuspendLayout();int first=grid.FirstDisplayedScrollingRowIndex;grid.Rows.Clear();int target=-1;
 string q=search.Text.Trim();foreach(string g in book.groups){
 var l=book.items.Where(x=>x.group==g&&(q==""||String.Join(" ",x.name,x.title,x.artist,x.note,x.path,x.group,x.Stamp).IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0)).ToList();
 if(l.Count==0&&q!="")continue;
 bool hide=closed.Contains(g)&&q=="";
 int k=grid.Rows.Add((hide?"  ▶   ":"  ▼   ")+g,l.Count+" 条");var r=grid.Rows[k];r.Tag=g;r.DefaultCellStyle.BackColor=Color.FromArgb(244,244,244);r.DefaultCellStyle.ForeColor=SystemColors.WindowText;
 if(Object.Equals(g,focus))target=k;
 if(hide)continue;
 IEnumerable<Mark> rows=l;
 switch(sort.SelectedIndex){case 1:rows=l.OrderBy(x=>x.title);break;case 2:rows=l.OrderBy(x=>x.artist);break;case 3:rows=l.OrderByDescending(x=>x.date);break;case 4:rows=l.OrderBy(x=>x.ms);break;}
 foreach(var b in rows){k=grid.Rows.Add("   "+b.name,b.Stamp,b.title,b.artist,b.note,b.path);grid.Rows[k].Tag=b;if(b==focus)target=k;}
 }
 grid.ClearSelection();if(target>=0){grid.CurrentCell=grid[0,target];grid.Rows[target].Selected=true;}
 else if(first>0&&first<grid.RowCount)grid.FirstDisplayedScrollingRowIndex=first;
 grid.ResumeLayout();Note(manual?"手动顺序":"当前为筛选或临时排序，清空搜索并选手动顺序后可拖动");
 }
 object Current(){return grid.CurrentRow!=null&&grid.CurrentRow.Selected?grid.CurrentRow.Tag:null;}
 List<Mark> Selected(){return grid.SelectedRows.Cast<DataGridViewRow>().OrderBy(r=>r.Index).Select(r=>r.Tag).OfType<Mark>().ToList();}
 void Change(Action fn,object focus){
 string old=Data.Json(book);
 try{fn();book.Normalize();Data.Save(Data.db,Data.Json(book));}
 catch{book=Book.Read(old);RefreshRows(null);throw;}
 undo.Add(old);if(undo.Count>20)undo.RemoveAt(0);RefreshRows(focus);
 }
 void Undo(){if(undo.Count==0)return;var s=undo.Last();var b=Book.Read(s);Data.Save(Data.db,s);undo.RemoveAt(undo.Count-1);book=b;RefreshRows(null);}
 void Play(){
 var c=Current();if(c is string){if(!closed.Remove((string)c))closed.Add((string)c);RefreshRows(c);return;}
 var b=c as Mark;if(b==null)return;
 if(!File.Exists(b.path))throw new Exception("文件不存在，请编辑书签修正路径。\n"+b.path);
 Send("play",b);
 }
 void Group(string old){
 var a=Fields(old==null?"新建分组":"重命名分组",new[]{"分组名"},new[]{old??""});if(a==null||a[0]==old)return;
 var g=a[0];if(g==""||book.groups.Contains(g)||old=="未分类")throw new Exception("组名为空、重复或属于保留组。");
 Change(()=>{if(old==null)book.groups.Add(g);else{book.groups[book.groups.IndexOf(old)]=g;foreach(var x in book.items.Where(b=>b.group==old))x.group=g;}},g);
 }
 void Edit(){var c=Current();if(c is string)Group((string)c);else if(c is Mark)Editor((Mark)c,false);}
 void Editor(Mark b,bool fresh){
 var a=Fields(fresh?"添加音频书签":"编辑音频书签",new[]{"书签名称","分组","时间点","备注","歌曲标题","艺术家","文件路径"},new[]{b.name,b.group,b.Stamp,b.note,b.title,b.artist,b.path},book.groups);
 if(a==null)return;long ms=Mark.Parse(a[2]);closed.Remove(a[1]);
 Change(()=>{bool reload=!String.Equals(b.path,a[6],StringComparison.OrdinalIgnoreCase);bool auto=a[0]==""||(a[0]==b.name&&b.name==b.title);b.name=a[0];b.ms=ms;b.note=a[3];b.title=a[4];b.artist=a[5];b.path=a[6];if(reload){AudioTags.Read(b,auto);}if(fresh||b.group!=a[1]){book.items.Remove(b);book.items.Add(b);}b.group=a[1];},b);
 }
 void Remove(){
 var l=Selected();string g=Current() as string;
 if(l.Count>0&&Ask("删除选中的 "+l.Count+" 条书签？音频文件会保留。"))Change(()=>book.items.RemoveAll(l.Contains),null);
 else if(l.Count==0&&g!=null&&g!="未分类"&&Ask("解散分组并移入未分类？"))Change(()=>{book.groups.Remove(g);foreach(var b in book.items.Where(b=>b.group==g))b.group="未分类";},null);
 }
 void MoveTo(){var l=Selected();if(l.Count==0)return;var a=Fields("移到指定分组末尾",new[]{"分组"},new[]{l[0].group},book.groups);if(a==null||a[0]=="")return;closed.Remove(a[0]);Change(()=>book.Move(l,a[0],null),l[0]);}
 void Shift(int d){
 if(!manual)return;var c=Current();if(c is string){int i=book.groups.IndexOf((string)c);if(i+d>=0&&i+d<book.groups.Count)Change(()=>{book.groups.RemoveAt(i);book.groups.Insert(i+d,(string)c);},c);return;}
 var b=c as Mark;if(b==null)return;int j=book.items.IndexOf(b)+d;if(j>=0&&j<book.items.Count&&book.items[j].group==b.group)Change(()=>{book.items.Remove(b);book.items.Insert(j,b);},b);
 }

 void Down(object s,MouseEventArgs e){start=e.Location;drag=e.Button==MouseButtons.Left&&manual?grid.HitTest(e.X,e.Y).RowIndex:-1;}
 void MoveMouse(object s,MouseEventArgs e){
 if(drag<0||e.Button!=MouseButtons.Left||Math.Abs(start.Y-e.Y)+Math.Abs(start.X-e.X)<8)return;
 int i=drag;drag=-1;if(i>=grid.RowCount)return;var c=grid.Rows[i].Tag;
 var l=Selected();if(c is Mark&&!l.Contains((Mark)c))l=new List<Mark>{(Mark)c};
 grid.DoDragDrop(new DragInfo{g=c as string,list=l},DragDropEffects.Move);drop=-1;grid.Invalidate();
 }
 class DragInfo{public string g;public List<Mark> list;}
 void Over(object s,DragEventArgs e){
 if(!manual||!e.Data.GetDataPresent(typeof(DragInfo)))return;e.Effect=DragDropEffects.Move;
 var p=grid.PointToClient(new Point(e.X,e.Y));int first=grid.FirstDisplayedScrollingRowIndex;
 if(p.Y<40&&first>0)grid.FirstDisplayedScrollingRowIndex=first-1;
 if(p.Y>grid.Height-36&&first>=0&&first+grid.DisplayedRowCount(false)<grid.RowCount)grid.FirstDisplayedScrollingRowIndex=first+1;
 int i=grid.HitTest(p.X,p.Y).RowIndex;
 if(i<0)i=p.Y<40?Math.Max(first,0):grid.RowCount;
 else{var r=grid.GetRowDisplayRectangle(i,false);if(p.Y>r.Top+r.Height/2)i++;}
 drop=i;grid.Invalidate();
 }
 void Drop(object s,DragEventArgs e){Safe(()=>{
 var d=e.Data.GetData(typeof(DragInfo)) as DragInfo;if(d==null||drop<0||!manual)return;
 int i=drop;drop=-1;object target=i<grid.RowCount?grid.Rows[i].Tag:null;
 if(d.g!=null){
 string next=target as string??(target==null?null:((Mark)target).group);
 if(next==d.g)return;
 Change(()=>{book.groups.Remove(d.g);book.groups.Insert(next==null?book.groups.Count:book.groups.IndexOf(next),d.g);},d.g);return;
 }
 var before=target as Mark;string g;
 if(before!=null)g=before.group;
 else if(i>0){var prev=grid.Rows[i-1].Tag;g=prev as string??((Mark)prev).group;}
 else{g=book.groups[0];before=book.items.FirstOrDefault(x=>x.group==g);}
 if(d.list.Count==0||d.list.Contains(before))return;
 closed.Remove(g);Change(()=>book.Move(d.list,g,before),d.list[0]);
 });}
 void Import(){
 using(var f=new OpenFileDialog{Filter="音频书签 / Vital Bookmarks|*.json;*.dat",InitialDirectory=Path.Combine(Data.root,@"profile\configuration")}){
 if(f.ShowDialog()!=DialogResult.OK)return;
 var b=Book.Read(File.ReadAllText(f.FileName));
 foreach(var item in b.items){
  if(item.title==Path.GetFileNameWithoutExtension(item.path)&&item.sub==0){
   bool def=item.name==item.title;string old=item.name;AudioTags.Read(item,def);
   if(item.artist!=""&&old==item.title+" - "+item.artist)item.name=item.title;
  }
 }
 var result=MessageBox.Show("导入 "+b.items.Count+" 条书签。\n是 = 合并，跳过相同 ID\n否 = 替换当前全部书签\n取消 = 返回","导入音频书签",MessageBoxButtons.YesNoCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button1);
 if(result==DialogResult.Cancel)return;
 if(result==DialogResult.No&&!Ask("确认替换当前全部书签？"))return;
 Change(()=>{if(result==DialogResult.No)book=b;else{var ids=new HashSet<string>(book.items.Select(x=>x.id));book.groups.AddRange(b.groups.Except(book.groups).ToList());book.items.AddRange(b.items.Where(x=>ids.Add(x.id)));}},null);
 }}
 static string DriveOf(Mark m){return m.path.Substring(0,2).ToUpperInvariant();}
 static string NewPath(Mark m,string to){return to+m.path.Substring(2);}
 void ReplaceDrive(string from,string to){
  if(!Regex.IsMatch(from,@"^[A-Z]:$")||!Regex.IsMatch(to,@"^[A-Z]:$")||from==to)throw new Exception("请选择不同的原盘符和新盘符。");
  var affected=book.items.Where(x=>DriveOf(x)==from).ToList();
  if(affected.Count==0)throw new Exception("没有匹配的书签。");
  Change(()=>{foreach(var m in affected)m.path=NewPath(m,to);},null);
  Note("已将 "+affected.Count+" 条书签从 "+from+" 改为 "+to+"，可点「撤销」整批恢复。");
 }
 void DriveDialog(){
  if(book.items.Count==0){Note("还没有可更改的书签。");return;}
  if(pending!=""){Note("请等待当前播放请求完成后再更换盘符。");return;}
  using(var f=new UI{Text="批量更换盘符",ClientSize=new Size(646,365),FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false}){
   var src=new ComboBox{Left=92,Top=19,Width=156,DropDownStyle=ComboBoxStyle.DropDownList};
   var dst=new ComboBox{Left=358,Top=19,Width=156,DropDownStyle=ComboBoxStyle.DropDownList};
   var count=new Label{Left=20,Top=68,Width=608,Height=30,ForeColor=SystemColors.WindowText};
   var preview=new TextBox{Left=20,Top=101,Width=606,Height=145,Multiline=true,ReadOnly=true,BackColor=SystemColors.Control,BorderStyle=BorderStyle.FixedSingle,ScrollBars=ScrollBars.Vertical,TabStop=false};
   var cancel=Btn("取消",()=>f.DialogResult=DialogResult.Cancel);cancel.Location=new Point(550,307);
   var apply=Btn("应用更改",()=>f.DialogResult=DialogResult.OK);apply.Location=new Point(445,307);
   f.Controls.AddRange(new Control[]{new Label{Text="原盘符",Left=20,Top=23,Width=70},src,new Label{Text="新盘符",Left=286,Top=23,Width=70},dst,count,preview,
    new Label{Text="范围包含所有分组及搜索隐藏项。只改书签路径，不移动文件，也不检查新盘是否已连接。",Left=20,Top=257,Width=606,Height=48},cancel,apply});
   f.CancelButton=cancel;
   Action update=()=>{
    var a=src.Text;var b=dst.Text;var rows=book.items.Where(x=>DriveOf(x)==a).ToList();
    apply.Enabled=b!=""&&a!=b&&rows.Count>0;
    count.Text=String.Format("将影响 {0} / {1} 条书签，涉及 {2} 个文件",rows.Count,book.items.Count,rows.Select(x=>x.path).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    preview.Text=apply.Enabled?String.Join("\r\n\r\n",rows.GroupBy(x=>x.path,StringComparer.OrdinalIgnoreCase).Take(3).Select(g=>"原   "+g.Key+"\r\n新   "+NewPath(g.First(),b))):"请选择新盘符以预览更改。";
   };
   dst.SelectedIndexChanged+=(s,e)=>update();
   src.SelectedIndexChanged+=(s,e)=>{dst.Items.Clear();for(char letter='A';letter<='Z';letter++){var v=letter+":";if(v!=src.Text)dst.Items.Add(v);}dst.SelectedIndex=-1;update();};
   src.Items.AddRange(book.items.Select(DriveOf).Distinct().OrderBy(x=>x).ToArray());src.SelectedIndex=0;
   if(f.ShowDialog(this)==DialogResult.OK)ReplaceDrive(src.Text,dst.Text);
  }
 }
 void Export(){
 using(var f=new SaveFileDialog{Filter="音频书签 JSON|*.json",FileName="音频书签-"+DateTime.Now.ToString("yyyyMMdd")+".json"}){
 if(f.ShowDialog()!=DialogResult.OK)return;
 if(!f.FileName.EndsWith(".json",StringComparison.OrdinalIgnoreCase)||String.Equals(f.FileName,Data.db,StringComparison.OrdinalIgnoreCase)||String.Equals(f.FileName,Data.cfg,StringComparison.OrdinalIgnoreCase))throw new Exception("请另选一个 JSON 文件");
 Data.Save(f.FileName,Data.Json(book));Note("已导出全部书签和手动顺序");
 }}
 void Connect(){
 if(Data.native){Send("ping");return;}
 bool remove=Data.Linked();
 var r=MessageBox.Show((remove?"当前已有连接。点“是”移除音频书签连接，保留其他脚本内容。":"点“是”备份并在 Foobox7 底栏脚本末尾追加一行连接入口。")+"\n"+Data.bar+"\n重启播放器后生效。\n\n点“否”只测试当前连接，点“取消”返回。","连接 Foobox7",MessageBoxButtons.YesNoCancel,MessageBoxIcon.Information,MessageBoxDefaultButton.Button3);
 if(r==DialogResult.Yes){Data.Link(!remove);Note("请正常退出并重新打开 Foobox7");}
 if(r==DialogResult.No)Send("ping");
 }
 void Send(string cmd,Mark b=null){
 string id=Guid.NewGuid().ToString("N");long t=Now();
 string text=id+"\n"+t+"\n"+(cmd=="edit"?"capture":cmd)+(b==null?"":"\n"+b.path+"\n"+b.sub+"\n"+b.ms)+"\nEND";
 Data.Save(Data.ipc+"request.txt",text);pending=id;sent=t;action=cmd;Note(cmd=="play"?"正在定位  "+b.name+"   "+b.Stamp:"正在连接 Foobox7…");
 }
 void Finish(){string requestId=pending;pending="";if(File.Exists(Data.ipc+"request.txt") && File.ReadLines(Data.ipc+"request.txt").FirstOrDefault()==requestId)File.Delete(Data.ipc+"request.txt");}
 void Tick(){
 if(player!=null && player.HasExited){
  if(action=="capture" && pending!="")ReadReply();
  CloseWithPlayer();return;
 }
 Hot();ReadReply();
 }
 void ReadReply(){
 if(pending=="")return;
 if(Now()-sent>(action=="play"?10000:2500)){Finish();Note("未收到回应。请确认 Foobox7 正在运行，首次使用请点「连接」。");return;}
 string r=Data.ipc+"reply.txt";if(!File.Exists(r))return;string[] a;
 try{a=File.ReadAllText(r).TrimStart('\uFEFF').Split('\n');}catch(IOException){return;}
 if(a.Length<3||a[0]!=pending||a.Last()!="END")return;
 Finish();
 if(a[1]=="error"){Note(a[2]);return;}
 if(a[1]=="ok"){Note(action=="ping"?"已连接 Foobox7":"已切换到所选书签");return;}
 if(a[1]=="track"&&a.Length==8){
 var b=new Mark{path=a[2],sub=int.Parse(a[3]),ms=long.Parse(a[4]),name=a[5],title=a[5],artist=a[6]};b.Check();
 if(action=="edit"){ShowMe();Editor(b,true);}
 else{closed.Remove(b.group);Change(()=>book.items.Add(b),b);Note("已添加到未分类   "+b.name+"  "+b.Stamp);}
 }}
 void ShowMe(){if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;Show();Activate();}
 [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr w,out int pid);
 [DllImport("user32.dll")]static extern bool RegisterHotKey(IntPtr h,int id,uint mods,uint vk);
 [DllImport("user32.dll")]static extern bool UnregisterHotKey(IntPtr h,int id);
 int myPid=Process.GetCurrentProcess().Id,prevPid=-1;bool host,dialog;
 void Unreg(){for(int i=0;i<3;i++)UnregisterHotKey(Handle,300+i);linkedHot=false;}
 void Hot(){
 int pid;GetWindowThreadProcessId(GetForegroundWindow(),out pid);
 if(pid!=prevPid){prevPid=pid;host=false;if(pid>0&&pid!=myPid)try{using(var p=Process.GetProcessById(pid))host=p.ProcessName.Equals("foobar2000",StringComparison.OrdinalIgnoreCase);}catch{}}
 bool want=opt.enabled&&!dialog&&Enabled&&(opt.global||host||ActiveForm==this);
 if(want==linkedHot)return;
 Unreg();if(!want)return;linkedHot=true;
 for(int i=0;i<3;i++){
 Keys k=(Keys)opt.keys[i];if(k==Keys.None)continue;
 uint m=(uint)((k.HasFlag(Keys.Control)?2:0)|(k.HasFlag(Keys.Alt)?1:0)|(k.HasFlag(Keys.Shift)?4:0));
 if(!RegisterHotKey(Handle,300+i,m|0x4000,(uint)(k&Keys.KeyCode)))Note("快捷键冲突或无法注册："+Options.labels[i]);
 }}
 protected override void WndProc(ref Message m){
 if(m.Msg==0x312&&m.WParam.ToInt32()>=300&&m.WParam.ToInt32()<303){int i=m.WParam.ToInt32()-300;if(opt.enabled&&Enabled&&!dialog)Safe(()=>Run(i));return;}base.WndProc(ref m);
 }
 void Run(int i){switch(i){case 0:Send("capture");break;case 1:Send("edit");break;case 2:ShowMe();break;case 3:Play();break;case 4:Edit();break;case 5:Remove();break;case 6:search.Focus();search.SelectAll();break;case 7:Group(null);break;case 8:Shift(-1);break;case 9:Shift(1);break;case 10:Undo();break;}}
 protected override bool ProcessCmdKey(ref Message msg,Keys key){
 if(search.Focused&&key==Keys.Enter){grid.Focus();if(grid.RowCount>0){foreach(DataGridViewRow row in grid.Rows)if(row.Tag is Mark){grid.CurrentCell=row.Cells[0];row.Selected=true;break;}}return true;}
 if(search.Focused&&key==Keys.Escape){search.Clear();grid.Focus();return true;}
 if(opt!=null&&opt.enabled&&grid.Focused){int i=Array.IndexOf(opt.keys,(int)key,3);if(i>=3){Safe(()=>Run(i));return true;}}
 return base.ProcessCmdKey(ref msg,key);
 }
 void Settings(){
 dialog=true;Unreg();try{
 using(var f=new UI{Text="音频书签  ·  快捷键",ClientSize=new Size(510,564),FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false}){
 var all=new CheckBox{Text="启用快捷键",Checked=opt.enabled,Left=20,Top=15,Width=130};
 var global=new CheckBox{Text="前三项在其他程序前台时也生效",Checked=opt.global,Left=167,Top=15,Width=325};
 f.Controls.AddRange(new Control[]{all,global,new Label{Text="点击右侧方框后直接按组合键。第 4 项起仅在书签表格中生效。",Left=18,Top=49,Width=490,Height=30}});
 var checks=new List<CheckBox>();var boxes=new List<TextBox>();var conv=new KeysConverter();
 Action<int[]> fill=keys=>{for(int i=0;i<keys.Length;i++){checks[i].Checked=keys[i]!=0;boxes[i].Tag=keys[i]==0?Options.Defaults()[i]:keys[i];boxes[i].Text=conv.ConvertToString((Keys)(int)boxes[i].Tag);}};
 for(int i=0;i<opt.keys.Length;i++){
 var check=new CheckBox{Text=Options.labels[i],Left=22,Top=83+i*37,Width=200};checks.Add(check);
 var box=new TextBox{Left=230,Top=82+i*37,Width=245,ReadOnly=true};boxes.Add(box);
 box.KeyDown+=(s,e)=>{e.SuppressKeyPress=true;if(new[]{Keys.ControlKey,Keys.ShiftKey,Keys.Menu}.Contains(e.KeyCode))return;box.Tag=(int)e.KeyData;box.Text=conv.ConvertToString(e.KeyData);check.Checked=true;};
 f.Controls.Add(check);f.Controls.Add(box);}
 fill(opt.keys);
 var reset=Btn("恢复默认",()=>{fill(Options.Defaults());all.Checked=true;global.Checked=false;});reset.Location=new Point(20,505);
 var ok=Btn("保存设置",()=>{var o=new Options{enabled=all.Checked,global=global.Checked};var used=new HashSet<int>();
 for(int i=0;i<boxes.Count;i++){int k=checks[i].Checked?(int)boxes[i].Tag:0;if(k!=0&&!used.Add(k))throw new Exception("有重复快捷键");
 if(i<3&&k!=0&&(k&(int)(Keys.Alt|Keys.Control))==0)throw new Exception("前三项请使用含 Ctrl 或 Alt 的组合键");o.keys[i]=k;}
 Data.Save(Data.cfg,Data.Json(o));opt=o;f.Close();});ok.Location=new Point(379,505);f.Controls.AddRange(new Control[]{reset,ok});f.ShowDialog(this);
 }}finally{dialog=false;Hot();}
 }
 [DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr w);
 [DllImport("user32.dll")]static extern bool ShowWindow(IntPtr w,int n);
 [STAThread]static void Main(string[] args){
 Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);

 Process player=null;
 try{
  if(args.Length!=0){
   int pid;
   if(args.Length!=2 || args[0]!="--host-pid" || !int.TryParse(args[1],out pid) || pid<=0)return;
   try{
    player=Process.GetProcessById(pid);
    // Keep the original process handle even if Windows later reuses its PID.
    if(player.Handle==IntPtr.Zero || player.HasExited)return;
   }catch(ArgumentException){return;}catch(InvalidOperationException){return;}
   catch(System.ComponentModel.Win32Exception){return;}
  }
  string suffix=player==null?"":"-"+player.Id;
  bool first;
  using(var guard=new Mutex(true,@"Local\FooboxAudioMarks1"+suffix,out first)){
   if(!first){
    using(var self=Process.GetCurrentProcess())
     foreach(var p in Process.GetProcessesByName(self.ProcessName))using(p){
      try{
       if(p.Id==self.Id || p.MainWindowHandle==IntPtr.Zero ||
          !String.Equals(p.MainModule.FileName,Application.ExecutablePath,StringComparison.OrdinalIgnoreCase))continue;
       ShowWindow(p.MainWindowHandle,9);SetForegroundWindow(p.MainWindowHandle);break;
      }catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
     }
    return;
   }
   Safe(()=>Application.Run(new MainUI(player)));
  }
 }finally{if(player!=null)player.Dispose();}
 }
}
