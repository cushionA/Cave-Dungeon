"""asset_impact の照合結果を、通信や素材本体を必要としない単独 HTML にする。"""

import base64
import hashlib
import json


def metadata(row):
    def fields(obj, names):
        return {k: str(obj[k]) for k in names.split() if obj.get(k) is not None}

    data = fields(row, "id feature description type priority status current guid")
    data["target"] = fields(row.get("target") or {}, "file object component property")
    data["binding"] = fields(row.get("binding") or {}, "guid localId")
    data["suggestion"] = fields(row.get("suggestion") or {}, "route next")
    data["references"] = [fields(item, "file line localId") for item in row.get("references", [])]
    data["addresses"] = [dict(fields(item, "group address file line"), labels=list(map(str, item.get("labels", []))))
                         for item in row.get("addresses", [])]
    for key in ("scenes", "warnings", "dependentIds"):
        data[key] = [str(v) for v in row.get(key, [])]
    return data


def build_html(results):
    # JSON 中の終了タグで script 要素を閉じさせない。実行できるのは固定のプログラムだけ。
    payload = json.dumps([metadata(r) for r in results], ensure_ascii=False, separators=(",", ":"))
    payload = payload.translate({ord(c): f"\\u{ord(c):04x}" for c in "<>&\u2028\u2029"})
    digest = base64.b64encode(hashlib.sha256(SCRIPT.encode()).digest()).decode()
    return PAGE.replace("__HASH__", digest) + payload + "</script>\n<script>" + SCRIPT + "</script></body></html>\n"


PAGE = """<!doctype html>
<html lang="ja"><head><meta charset="utf-8">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; script-src 'sha256-__HASH__'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>素材と参照先 | Cave Dungeon</title>
<style>
:root{color-scheme:light dark;--bg:#f4f6f7;--card:white;--ink:#182b37;--sub:#526572;--line:#d9e1e4;
 --accent:#006b59;--tint:#e4f5ee;--hot:#a43d1a;--watch:#89570b}
@media(prefers-color-scheme:dark){:root{--bg:#111a21;--card:#1a2832;--ink:#edf2f3;--sub:#afc1ca;
 --line:#374b58;--accent:#8be6cf;--tint:#19433e;--hot:#ffab88;--watch:#ffd491}}
*{box-sizing:border-box}
body{margin:0 auto;padding:32px 4vw;max-width:1440px;background:var(--bg);color:var(--ink);
 font:14px/1.6 system-ui,"Yu Gothic",sans-serif;overflow-wrap:anywhere}
header,.bar{display:flex;align-items:center;justify-content:space-between;gap:12px;flex-wrap:wrap}
h1{margin:0;font-size:26px;letter-spacing:.04em}
small,label,.bar,.head{font-size:12px;color:var(--sub)}
header small{letter-spacing:.18em;font-weight:bold;color:var(--accent)}
input,select,button{font:inherit;color:var(--ink);background:var(--card);border:1px solid var(--line);
 border-radius:7px;padding:8px;min-width:0;min-height:40px}
button,summary,select{cursor:pointer}
button{font-weight:600;color:var(--accent);padding-inline:15px}
button:hover,summary:hover,details[open]>summary{background:var(--tint)}
:focus-visible{outline:2px solid var(--accent);outline-offset:-2px}
#filters{display:grid;grid-template-columns:1fr 1.4fr 1.2fr 1.5fr 1.6fr 2fr;gap:12px;margin:20px 0}
label{display:flex;min-width:0;flex-direction:column;gap:4px;font-weight:600}
label>*{font-size:14px;font-weight:400}
#search{grid-column:1/-1}
input{padding:12px 16px}
.bar{margin:14px 0;gap:6px}
.bar select{min-height:34px;padding:5px}
#count{font-size:16px;font-weight:700;color:var(--accent)}
#list,.head{background:var(--card)}
.head,summary{display:grid;grid-template-columns:5em minmax(0,1fr) 13em 5em 5em 24px;
 align-items:center;column-gap:14px;padding:14px 18px}
.head{font-size:14px;padding-block:9px;background:var(--ink);color:var(--card);border-radius:9px 9px 0 0}
.head span:nth-last-child(-n+3),.n{text-align:right}
details{border-bottom:1px solid var(--line)}
summary::-webkit-details-marker{display:none}
summary:after{content:"＋";color:var(--accent);font-size:18px;text-align:right}
details[open]>summary:after{content:"−"}
summary b{font-weight:600;display:-webkit-box;-webkit-line-clamp:2;-webkit-box-orient:vertical;overflow:hidden}
summary span{min-width:0}
summary small{display:block;margin-top:3px}
.n{font-size:17px;font-variant-numeric:tabular-nums}
.p{color:var(--sub);font-weight:bold}
.p:before{content:"";display:inline-block;background:currentColor;width:8px;height:8px;border-radius:50%;margin-right:7px}
.high{color:var(--hot)}.medium{color:var(--watch)}
.info{display:grid;grid-template-columns:1fr 1fr;gap:24px;padding:20px}
dl{margin:0;display:grid;grid-template-columns:6em 1fr;align-content:start;gap:10px}
dt{font-weight:600;color:var(--sub)}
dd{margin:0;user-select:all}
.info b{color:var(--accent)}
ul{padding-left:18px;font-size:13px;max-height:230px;overflow:auto;margin:6px 0 14px}
li+li{margin-top:5px}
footer,#empty{text-align:center;padding:24px 0;color:var(--sub)}
@media(max-width:820px){
 body{padding:16px 3vw}
 #filters{grid-template-columns:1fr 1fr 1fr;gap:8px}
 .head{display:none}
 summary{grid-template-columns:auto 1fr auto auto 20px;padding:12px;gap:8px}
 summary span:nth-child(2){grid-row:1;grid-column:1/-1}
 summary span:nth-child(3){font-size:12px}
 .n{font-size:13px}.n:before{content:attr(data-label);color:var(--sub);margin-right:4px}
 .info{grid-template-columns:1fr;padding:14px;gap:15px}
}
</style></head><body>
<header><div><small>CAVE DUNGEON</small><h1>素材と参照先</h1></div><button id="reset">条件をクリア</button></header>
<div id="filters">
<label id="search">キーワード<input id="q" type="search" placeholder="日本語・ID・参照先を検索（空白で絞り込み）"></label>
<label>優先度<select id="priority"></select></label>
<label>種類<select id="type"></select></label>
<label>状態<select id="status"></select></label>
<label>交換候補<select id="route"></select></label>
<label>確認項目<select id="warning"></select></label>
<label>影響するシーン<select id="scene"></select></label>
</div>
<div class="bar"><span id="count" role="status"></span>
<select id="order" aria-label="並び順"><option value="priority">優先度が高い順</option>
<option value="references">参照が多い順</option><option value="scenes">シーンが多い順</option>
<option value="id">ID 順</option></select></div>
<div class="head"><span>優先度</span><span>素材・ID</span><span>種類・状態</span><span>参照</span><span>シーン</span><span></span></div>
<div id="list"></div><p id="empty" hidden>該当する素材がありません。検索条件やレポートの出力範囲を確認してください。</p>
<noscript>表示にはブラウザの JavaScript が必要です。</noscript>
<footer><button id="more" hidden>さらに表示</button><p>行を開くと参照箇所と対象欄を確認できます。参照数は保存済みテキスト内の出現回数です。</p></footer>
<script type="application/json" id="assets">"""


SCRIPT = r"""
"use strict";
const byId = id => document.getElementById(id);
const rows = JSON.parse(byId("assets").textContent);
const labels = new Map(Object.entries({
  high:"高",medium:"中",low:"低",pending:"差し替え待ち",placed:"配置済み",file:"ファイル",
  manual:"代表欄の情報不足",addressable:"Addressables 登録",shared:"複数の参照",
  promote:"Clip・材質",visual:"召喚用外見",
  "check-target":"対象欄を確認","dependent-rows":"関連する行あり","not-indexed":"索引に未登録"
}));
const label = v => labels.get(v) || v || "—";
const priorities = ["high","medium","low"];
const rank = v => priorities.includes(v) ? priorities.indexOf(v) : 3;
const normal = text => text.normalize("NFKC").toLowerCase();
const filters = {priority:r=>[r.priority],type:r=>[r.type],status:r=>[r.status],route:r=>[r.suggestion.route],
  warning:r=>r.warnings,scene:r=>r.scenes};
for(const [id,values] of Object.entries(filters)){
  const select = byId(id);
  select.add(new Option("すべて",""));
  const options = [...new Set(rows.flatMap(values).filter(Boolean))].sort();
  if(id==="priority") options.sort((a,b)=>rank(a)-rank(b));
  for(const value of options) select.add(new Option(id==="scene" ? value.replace(/^Assets\/Scenes\//,"") : label(value),value));
  select.disabled = !options.length;
}
function add(parent,tag,text,cls=""){
  const el=document.createElement(tag);
  el.className=cls;
  el.textContent=text ?? "";
  parent.append(el);
  return el;
}
function expand(item,row){
  const info=add(item,"div","","info"), fields=add(info,"dl"), links=add(info,"div");
  const target=row.target;
  for(const [name,value] of [
    ["素材 ID",row.id],["予定確認",row.suggestion.next],["機能",row.feature],["説明",row.description],["ファイル",row.current],
    ["GUID",row.guid],["保存時 ID",row.binding.localId],["差し替え先",target.file],["オブジェクト",target.object],
    ["対象欄",[target.component,target.property].filter(Boolean).join(".")],["確認項目",row.warnings.map(label).join("、")]
  ]) if(value){ add(fields,"dt",name); add(fields,"dd",value); }
  for(const [title,entries] of [
    ["参照元",row.references.map(r=>r.file+":"+r.line+(r.localId?"　local ID "+r.localId:""))],
    ["影響するシーン",row.scenes],["関連する素材 ID",row.dependentIds],
    ["Addressables",row.addresses.map(r=>r.group+" / "+(r.address||"—")+
      (r.labels.length?"　ラベル "+r.labels.join("、"):"")+(r.file?"　"+r.file+":"+r.line:""))]
  ]) if(entries.length){
    add(links,"b",title+"　"+entries.length);
    const ul=add(links,"ul");
    for(const entry of entries) add(ul,"li",entry);
  }
  if(!links.childElementCount) add(links,"small","索引に参照情報がありません。");
}
function valuesOf(obj){
  return typeof obj==="string" ? obj : Object.values(obj).map(valuesOf).join(" ");
}
const searchText = new Map(rows.map(r=>[r,normal(valuesOf(r)+" "+r.warnings.map(label).join(" "))]));
let matches, shown;
function more(){
  for(const row of matches.slice(shown,shown+40)){
    const item=add(byId("list"),"details"), summary=add(item,"summary");
    add(summary,"span",label(row.priority),"p "+(priorities.includes(row.priority)?row.priority:""));
    const name=add(summary,"span");
    add(name,"b",row.description?.split("。参照元は")[0] || row.current || row.id);
    add(name,"small",row.id);
    const type=add(summary,"span",row.type);
    add(type,"small",label(row.status)+(row.suggestion.route?"・交換候補":""));
    for(const [key,title] of [["references","参照"],["scenes","シーン"]])
      add(summary,"span",row[key].length,"n").dataset.label=title;
    item.addEventListener("toggle",()=>{if(item.open && item.childElementCount===1) expand(item,row);});
  }
  shown=byId("list").childElementCount;
  byId("more").hidden=shown>=matches.length;
  byId("more").textContent="さらに表示　残り "+(matches.length-shown)+" 件";
}
function render(){
  const terms=normal(byId("q").value).trim().split(/\s+/);
  matches=rows.filter(r=>terms.every(term=>searchText.get(r).includes(term)) &&
    Object.entries(filters).every(([id,values])=>!byId(id).value || values(r).includes(byId(id).value)));
  const order=byId("order").value;
  matches.sort((a,b)=>order==="priority" ? rank(a.priority)-rank(b.priority) :
    order==="id" ? (a.id||"").localeCompare(b.id||"") : b[order].length-a[order].length);
  byId("list").replaceChildren();
  byId("count").textContent=matches.length+" / "+rows.length+" 件";
  byId("empty").hidden=matches.length>0;
  shown=0;
  more();
}
byId("filters").addEventListener("input",render);
byId("order").addEventListener("change",render);
byId("more").addEventListener("click",more);
byId("reset").addEventListener("click",()=>{
  for(const el of document.querySelectorAll("select,input")) el.value=el.tagName==="SELECT" ? el.options[0].value : "";
  render();
  byId("q").focus();
});
render();
"""
