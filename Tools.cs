using System;
using System.IO;
using System.Windows.Forms;
using System.Drawing;
partial class ProjectTime {
 readonly FlowLayoutPanel tools=new FlowLayoutPanel{Dock=DockStyle.Top,Padding=new Padding(6,2,6,2),AutoSize=true};
 void Tool(string text,Action action){
 var button=new Button{Text=text,AutoSize=true,Padding=new Padding(5,1,5,1)};
 button.Click+=(o,e)=>{try{action();}catch(Exception ex){hint.Text=ex.Message;}};
 tools.Controls.Add(button);
 }
 void BuildTools(TabControl tabs){
 Controls.Add(tools);
 Tool(Loc.T("Файлы…","Files…"),()=>{
 using(var dlg=new OpenFileDialog{Multiselect=true,Filter=Loc.T("3MF и G-code|*.3mf;*.gcode|Экспорт G-code|*.gcode.3mf|Просмотр G-code|*.gcode;*.3mf","3MF and G-code|*.3mf;*.gcode|G-code export|*.gcode.3mf|View G-code|*.gcode;*.3mf"),FilterIndex=tabs.SelectedTab==preview?3:tabs.SelectedIndex==1?2:1}){
 if(dlg.ShowDialog(this)==DialogResult.OK)ImportPaths(dlg.FileNames,tabs);}
 });
 Tool(Loc.T("Папка…","Folder…"),()=>{
 using(var dlg=new FolderBrowserDialog{ShowNewFolderButton=false,Description=Loc.T("Открыть папку на текущей вкладке","Open folder on the current tab")}){
 if(dlg.ShowDialog(this)!=DialogResult.OK)return;
 if(tabs.SelectedIndex==1){if(!quick.Working)quick.Choose(null,dlg.SelectedPath);else hint.Text=Loc.T("Дождитесь чтения экспортов.","Wait for exports to finish loading.");}
 else Open(dlg.SelectedPath,TreeScan.Files(dlg.SelectedPath));}
 });
 deep.Dock=DockStyle.None;deep.AutoSize=true;deep.Margin=new Padding(4,8,14,2);
 tools.Controls.Add(deep);
 Tool(Loc.T("Фото для выбранного…","Photo for selection…"),()=>{
 string file=tabs.SelectedIndex==1?quick.Chosen:(Selected().Length==1?Selected()[0].path:null);
 if(file==null){hint.Text=Loc.T("Выберите один файл на текущей вкладке.","Select one file on the current tab.");return;}
 PickPhoto(file,null);
 });
 tabs.SelectedIndexChanged+=(o,e)=>tools.Visible=tabs.SelectedTab!=photo;
 }
}

