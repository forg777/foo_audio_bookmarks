// Native foobar2000 adapter, Win32. Uses the same local request format as the JSplitter adapter.
#include <foobar2000/SDK/foobar2000.h>
#include <windows.h>
#include <cmath>
#include <cstring>
#include <shellapi.h>
#include <string>
#include <sstream>
#include <fstream>
#include <vector>
#include <chrono>
#include <algorithm>
#include <filesystem>
#include <regex>
DECLARE_COMPONENT_VERSION("音频书签", "0.2.2", "按文件路径收藏、整理和试听音频片段。")
VALIDATE_COMPONENT_FILENAME("foo_audio_bookmarks.dll")
namespace {
namespace fs = std::filesystem;
using namespace std;
fs::path folder() {
 wchar_t buf[32768]={};
 GetModuleFileNameW(core_api::get_my_instance(),buf,32768);
 return fs::path(buf).parent_path();
}
fs::path ipc(){return folder().parent_path().parent_path()/L"AudioMarks"/L"通信";}
string lastID,active;
string itemPath;
unsigned sub;
long long position,deadline,seekAt;
UINT_PTR timerID=0;
long long nowMS(){return chrono::duration_cast<chrono::milliseconds>(chrono::system_clock::now().time_since_epoch()).count();}
string clean(string v){ for(auto& c:v)if(c=='\r'||c=='\n')c=' ';return v; }
void reply(const string& s){
 ofstream f(ipc()/L"reply.txt",ios::binary|ios::trunc);
 f<<lastID<<"\n"<<s<<"\nEND";active.clear();
}
bool same(const metadb_handle_ptr& h){
 return h.is_valid() && h->get_subsong_index()==sub && _wcsicmp(fs::u8path(h->get_path()+7).c_str(),fs::u8path(itemPath).c_str())==0;
}
bool matches(const metadb_handle_ptr& h){
 return h.is_valid() && !strncmp(h->get_path(),"file://",7) && same(h);
}
void poll(){
 auto req=ipc()/L"request.txt";
 if(active.empty()&&GetFileAttributesW(req.c_str())==INVALID_FILE_ATTRIBUTES)return;
 static_api_ptr_t<playback_control> pc;
 metadb_handle_ptr cur;pc->get_now_playing(cur);
 ifstream in(req,ios::binary);
 vector<string> a;string line;
 while(a.size()<8&&getline(in,line))a.push_back(line);
 if(a.size()>=4&&a.back()=="END"&&a[0]!=lastID&&a[0].size()==32){
  lastID=a[0];active.clear();
  if(std::abs(nowMS()-stoll(a[1]))>5000)return;
  if(a[2]=="ping")return reply("ok");
  if(a[2]=="capture"){
   if(!cur.is_valid()||strncmp(cur->get_path(),"file://",7))return reply("error\n请先播放本地文件");
   auto t=llround(pc->playback_get_position()*1000);
   string path=cur->get_path()+7;
   auto field=[&](const char* spec){titleformat_object::ptr fmt;static_api_ptr_t<titleformat_compiler>()->compile_safe(fmt,spec);pfc::string8 text;cur->format_title(nullptr,text,fmt,nullptr);return clean(text.c_str());};
   return reply("track\n"+path+"\n"+to_string(cur->get_subsong_index())+"\n"+to_string(t)+"\n"+field("$if2($meta(title,0),%filename%)")+"\n"+field("$if2($meta(artist,0),)"));
  }
  static regex audio(R"rx(^[a-z]:\\[^:*?"<>|\r\n]+\.(mp3|wav|wave|flac|ape|m4a|aac|ogg|opus|wv|wma|aif|aiff|alac|dsf|dff|tak|tta|cue|mp4|mka|mpc|ac3|dts)$)rx",regex::icase);
  if(a.size()!=7||a[2]!="play"||!regex_match(a[3],audio)||!fs::is_regular_file(fs::u8path(a[3])))return reply("error\n无效音频路径");
  itemPath=a[3];sub=stoul(a[4]);position=stoll(a[5]);if(position<0)return reply("error\n无效时间");
  active=lastID;deadline=nowMS()+8000;seekAt=0;
  if(!matches(cur)){
   static_api_ptr_t<playlist_manager> pm;
   const char* name="音频书签 · 试听";
   auto idx=pm->find_or_create_playlist(name,pfc_infinite);
   if(idx==pfc_infinite)return reply("error\n不能创建试听列表");
   metadb_handle_ptr h;
   static_api_ptr_t<metadb>()->handle_create(h,make_playable_location(("file://"+itemPath).c_str(),sub));
   auto count=pm->playlist_get_item_count(idx);t_size n=0;
   for(;n<count;++n){metadb_handle_ptr v;pm->playlist_get_item_handle(v,idx,n);if(matches(v))break;}
   if(n==count){
    metadb_handle_list list;list.add_item(h);
    pm->playlist_insert_items(idx,count,list,bit_array_false());
    if(pm->playlist_get_item_count(idx)<=n)return reply("error\n无法加入试听列表");
   }
   metadb_handle_ptr verified;pm->playlist_get_item_handle(verified,idx,n);
   if(!matches(verified))return reply("error\n曲目不匹配");
   if(!pm->playlist_execute_default_action(idx,n))reply("error\n播放器拒绝切歌");return;
  }
 }
 if(active.empty())return;
 if(nowMS()>deadline)return reply("error\n定位超时");
 if(!matches(cur)){if(seekAt)reply("error\n目标曲目已改变");return;}
 if(!pc->playback_can_seek())return;
 if(cur->get_length()>0&&position>=cur->get_length()*1000)return reply("error\n时间超出长度");
 if(!seekAt){pc->pause(false);pc->playback_seek(position/1000.0);seekAt=nowMS();return;}
 if(std::abs(pc->playback_get_position()*1000-position-(nowMS()-seekAt))<600)reply("ok");
}
void CALLBACK tick(HWND,UINT,UINT_PTR,DWORD){
 static bool busy=false;if(busy)return;busy=true;
 try{poll();}catch(...){try{reply("error\n无法执行播放请求");}catch(...){}}
 busy=false;
}
class App:public initquit {
 public:void on_init()override{timerID=SetTimer(nullptr,0,65,tick);}
 void on_quit()override{if(timerID)KillTimer(nullptr,timerID);}
};
static initquit_factory_t<App> app;
class Commands:public mainmenu_commands {
 public:t_uint32 get_command_count()override{return 1;}
 GUID get_command(t_uint32)override{static const GUID id={0x904a2f73,0x7cf4,0x49ef,{0x90,0xdb,0xac,0x2f,0xa6,0xbc,0x15,0x94}};return id;}
 void get_name(t_uint32,pfc::string_base& out)override{out="音频书签";}
 bool get_description(t_uint32,pfc::string_base& out)override{out="管理与试听收藏的音频片段";return true;}
 GUID get_parent()override{return mainmenu_groups::view;}
 void execute(t_uint32,mainmenu_commands::ctx_t)override{
  auto exe=folder()/L"AudioMarks.exe";
  const auto args = L"--host-pid " + std::to_wstring(GetCurrentProcessId());
  if((INT_PTR)ShellExecuteW(nullptr,L"open",exe.c_str(),args.c_str(),folder().c_str(),SW_SHOWNORMAL)<=32)
   popup_message::g_show("未能启动管理器","音频书签");
 }
};
static mainmenu_commands_factory_t<Commands> menu;
}

