const root=document.getElementById("board-gameplay");
if(root) {
const $=id=>document.getElementById("bg-"+id);
const id=root.dataset.id;
const kinds={Neutral:"Neutre",Challenge:"Épreuve",Bonus:"Bonus",Malus:"Malus",Event:"Événement"};
const effects={
 Bonus:[["CATALOG","Catalogue"],["ADD_POINTS","Gain de points"],["RANDOM_ITEM","Objet aléatoire"]],
 Malus:[["CATALOG","Catalogue"],["LOSE_POINTS","Perte de points"],["FORCE_DIFFICULTY","Difficulté imposée"],
        ["FORCE_MOVEMENT","Déplacement forcé"],["FORCE_CATEGORY","Catégorie imposée"]],
 Event:[["CATALOG","Catalogue événementiel"]]
};
let editor=null, cells=new Map(), bindings=new Map(), enabledEvents=[], selected=null, dirty=false, busy=false;
let boardPage=1, challengePage=1, boardTicket=0, challengeTicket=0, categories=[];
const names=new Map();
const el=(tag,txt)=>{const e=document.createElement(tag);if(txt!==undefined)e.textContent=txt;return e;};
const opt=(v,t)=>new Option(t,String(v));
function status(message,error=false){$("status").textContent=message;$("status").classList.toggle("text-danger",error);}
function url(key,params={}){const u=new URL(root.dataset[key],location.href);for(const [k,v] of Object.entries(params))if(v!==null&&v!==undefined)u.searchParams.set(k,v);return u;}
async function get(key,params={}){
 const r=await fetch(url(key,params),{credentials:"same-origin",headers:{Accept:"application/json"}});
 if(!r.ok){const d=await r.json().catch(()=>({}));throw Error(d.error??"HTTP "+r.status);}
 return r.json();
}
function mark(){dirty=true;status("Modifications non enregistrées.");}
function neutral(cellId){return {cellId,kind:"Neutral",challengeIds:[],exhaustion:"Neutral",maxActivations:null,effect:null};}
function active(){return cells.get(selected)??neutral(selected);}
function editable(){return editor&&!editor.game.isArchived&&!busy;}
function canConfigure(p){return p&&p.role!=="Start"&&!(p.role==="Finish"&&editor.game.modeTag==="AKIBA_QUEST");}
function cellName(p){return (p.label||p.cellId)+" · "+({Normal:"Normale",Start:"Départ",Finish:"Arrivée"}[p.role]??p.role);}
function list(){
 const q=$("filter").value.trim().toLowerCase();
 const arr=editor.cells.filter(p=>[p.label,p.cellId,p.role,p.surfaceId].some(s=>s.toLowerCase().includes(q)));
 $("cells").replaceChildren(...arr.map(p=>opt(p.cellId,cellName(p)+" — "+kinds[(cells.get(p.cellId)??neutral(p.cellId)).kind])));
 $("cells").value=selected??"";
}
function orphans(){
 const host=$("orphans");host.replaceChildren();
 const current=new Set(editor.cells.map(x=>x.cellId));
 for(const [key,c] of cells){
  if(current.has(key))continue;
  const row=el("div");row.append(el("p","Case disparue : "+key+" ("+kinds[c.kind]+")"));
  const b=el("button","Retirer cette affectation");b.type="button";b.className="btn btn-outline-danger btn-sm mb-2";
  b.disabled=!editable();b.onclick=()=>{if(confirm("Retirer l'affectation de la case disparue ?")){cells.delete(key);mark();orphans();}};
  row.append(b);host.append(row);
 }
}
function number(id){const v=$(id).value;return v===""?null:Number(v);}
function fillEffects(c){
 const entries=[...(effects[c.kind]??[])];
 if(c.effect?.code==="EVENT")entries.push(["EVENT","Ancienne référence F6"]);
 $("effects").hidden=entries.length===0;
 $("effect").replaceChildren(...entries.map(([v,t])=>opt(v,t)));
 const e=c.effect;
 if(e)$("effect").value=e.code;
 const code=$("effect").value;
 $("amount-field").hidden=!["ADD_POINTS","LOSE_POINTS","FORCE_DIFFICULTY","FORCE_MOVEMENT"].includes(code);
 $("amount-label").textContent=code==="FORCE_DIFFICULTY"?"Difficulté (1–10)":code==="FORCE_MOVEMENT"?"Nombre de cases":"Points";
 $("amount").max=code==="FORCE_DIFFICULTY"?"10":code==="FORCE_MOVEMENT"?"100":"100000";
 $("amount").value=e?.amount??"";
 $("category-field").hidden=code!=="FORCE_CATEGORY";
 $("category").replaceChildren(opt("","Choisir une catégorie"),...categories.map(x=>opt(x.id,x.name)));
 if(e?.categoryId!=null&&!categories.some(x=>x.id===e.categoryId))$("category").append(opt(e.categoryId,"Catégorie absente #"+e.categoryId));
 $("category").value=e?.categoryId??"";
 $("event-field").hidden=code!=="EVENT";$("event").value=e?.eventCode??"";
 $("catalog-field").hidden=code!=="CATALOG";
 const available=(editor.mechanics??[]).filter(x=>x.kind===c.kind&&x.cellAllowed);
 const choices=available.map(x=>opt(refValue(x),x.name+" — "+x.code+" (r"+x.revision+")"));
 const ref=e?.catalog;
 if(ref&&!available.some(x=>refValue(x)===refValue(ref)))choices.push(opt(refValue(ref),"À revoir : "+ref.code+" (r"+ref.revision+")"));
 $("catalog").replaceChildren(opt("","Choisir une mécanique"),...choices);
 $("catalog").value=ref?refValue(ref):"";
}
function refValue(ref){return ref.code+"@"+ref.revision;}
function parseRef(value){if(!value)return null;const [code,r]=value.split("@");return {code,revision:Number(r)};}
function renderGlobal(){
 const available=(editor.mechanics??[]).filter(x=>x.kind==="Event"&&x.globalAllowed);
 const options=available.map(x=>opt(refValue(x),x.name+" (r"+x.revision+")"));
 for(const ref of enabledEvents)if(!available.some(x=>refValue(x)===refValue(ref)))
  options.push(opt(refValue(ref),"À revoir : "+ref.code+" (r"+ref.revision+")"));
 $("global-events").replaceChildren(...options);
 for(const o of options)o.selected=enabledEvents.some(r=>refValue(r)===o.value);
 $("global-events").disabled=!editable();
}
function sequence(c){
 const host=$("ordered");host.replaceChildren();
 c.challengeIds.forEach((v,i)=>{
  const li=el("li",names.has(v)?names.get(v)+" (#"+v+")":"Épreuve #"+v);
  for(const [label,action,disabled] of [
    ["↑",()=>{[c.challengeIds[i-1],c.challengeIds[i]]=[c.challengeIds[i],c.challengeIds[i-1]];},i===0],
    ["↓",()=>{[c.challengeIds[i+1],c.challengeIds[i]]=[c.challengeIds[i],c.challengeIds[i+1]];},i===c.challengeIds.length-1],
    ["Retirer",()=>c.challengeIds.splice(i,1),false]
  ]){
   const b=el("button",label);b.type="button";b.className="btn btn-sm btn-outline-secondary ms-2";b.disabled=disabled||!editable();
   b.onclick=()=>{action();cells.set(selected,c);mark();sequence(c);};li.append(b);
  }host.append(li);
 });
}
function renderCell(){
 const p=editor.cells.find(x=>x.cellId===selected);
 $("fields").hidden=!p;
 $("cell-title").textContent=p?cellName(p):"Sélectionner une case";
 if(!p)return;
 const c=active(), can=!!editable()&&canConfigure(p);
 $("kind").value=c.kind;$("sequence").hidden=c.kind!=="Challenge";$("exhaustion").value=c.exhaustion;
 $("limit-field").hidden=c.kind==="Neutral";$("limit").value=c.maxActivations??"";
 fillEffects(c);sequence(c);
 for(const key of ["kind","exhaustion","limit","effect","amount","category","event","catalog","add"])$(key).disabled=!can;
 if(!can&&editable()&&c.kind!=="Neutral"){
  const b=el("button","Rétablir la neutralité");b.type="button";b.className="btn btn-outline-warning btn-sm ms-2";
  b.onclick=()=>{cells.delete(selected);mark();list();renderCell();};$("cell-title").append(b);
 }
}
function storeFields(reset=false){
 if(!selected||!editable())return;
 const prev=active(), kind=$("kind").value;
 const c=kind===prev.kind?prev:{...neutral(selected),kind};
 c.kind=kind;
 if(kind==="Neutral"){cells.delete(selected);mark();list();renderCell();return;}
 if(!reset){
  c.maxActivations=number("limit");
  if(kind==="Challenge")c.exhaustion=$("exhaustion").value;
  else {
   const code=$("effect").value;
   c.effect={code,amount:null,categoryId:null,eventCode:null};
   if(["ADD_POINTS","LOSE_POINTS","FORCE_DIFFICULTY","FORCE_MOVEMENT"].includes(code))c.effect.amount=number("amount");
   if(code==="FORCE_CATEGORY")c.effect.categoryId=number("category");
   if(code==="EVENT")c.effect.eventCode=$("event").value.trim().toUpperCase();
   if(code==="CATALOG")c.effect.catalog=parseRef($("catalog").value);
  }
 }else if(kind!=="Challenge"){
  const code=effects[kind][0][0];c.effect={code,amount:null,categoryId:null,eventCode:null};
 }
 cells.set(selected,c);mark();list();if(reset)renderCell();
}
function stageRows(){
 $("quest").hidden=editor.game.modeTag!=="AKIBA_QUEST";const host=$("stages");host.replaceChildren();
 const valid=new Set(editor.questStages.map(s=>s.id));
 for(const s of editor.questStages){
  const b=bindings.get(s.id), row=el("div");row.className="row g-2 align-items-center mb-3";
  const label=el("div",(s.kind==="collect"?"Collecte : ":"Déblocage : ")+(s.label||s.id));label.className="col-md-4";
  const col1=el("div");col1.className="col-md-4";const sel=el("select");sel.className="form-select";sel.setAttribute("aria-label","Case de "+(s.label||s.id));
  const options=editor.cells.filter(p=>p.role==="Normal");
  sel.append(opt("","Non affectée"),...options.map(p=>opt(p.cellId,cellName(p))));
  if(b&&!options.some(p=>p.cellId===b.cellId))sel.append(opt(b.cellId,"Case absente ou spéciale : "+b.cellId));
  sel.value=b?.cellId??"";col1.append(sel);
  const col2=el("div");col2.className="col-md-4";const token=el("input");token.className="form-control";token.maxLength=64;
  token.placeholder="Code du jeton";token.setAttribute("aria-label","Jeton de "+(s.label||s.id));token.value=b?.tokenCode??"";col2.append(token);
  const update=()=>{if(!sel.value)bindings.delete(s.id);else bindings.set(s.id,{stageId:s.id,cellId:sel.value,tokenCode:token.value.trim().toUpperCase()});mark();};
  sel.disabled=token.disabled=!editable();sel.onchange=update;token.oninput=update;row.append(label,col1,col2);host.append(row);
 }
 if(!editor.questStages.length)host.append(el("p","Aucune étape définie. Utilisez les réglages du jeu."));
 for(const [key] of bindings)if(!valid.has(key)){
  const b=el("button","Retirer l'étape disparue : "+key);b.type="button";b.className="btn btn-outline-danger btn-sm";b.disabled=!editable();
  b.onclick=()=>{if(confirm("Retirer cette affectation Quest ?")){bindings.delete(key);mark();stageRows();}};host.append(b);
 }
}
function loadEditor(d){
 editor=d;cells=new Map((d.saved?.configuration.cells??[]).map(c=>[c.cellId,c]));
 bindings=new Map((d.saved?.configuration.questBindings??[]).map(b=>[b.stageId,b]));
 enabledEvents=d.saved?.configuration.enabledEvents??[];
 selected=d.cells[0]?.cellId??null;dirty=false;
 $("current").textContent=(d.board?d.board.name+" · Plateau #"+d.board.id+" · révision "+d.board.revision:"Aucun plateau sélectionné")
  +(d.finishCellId?" · Arrivée "+(d.cells.find(c=>c.cellId===d.finishCellId)?.label||d.finishCellId):"")+" · Jeu révision "+d.game.draftRevision+" · "+(d.saved?"Brouillon fonctionnel révision "+d.saved.revision:"Nouveau brouillon");
 $("issues").replaceChildren(...d.issues.map(x=>el("li",x)));
 $("rebase").hidden=!d.needsRebase;$("confirm").checked=false;
 $("editor").hidden=!d.board;$("submit").disabled=d.game.isArchived;
 list();orphans();renderCell();stageRows();renderGlobal();
 status(d.game.isArchived?"Jeu archivé : lecture seule.":"Brouillon chargé.");
}
async function boards(page){
 if(busy)return;
 const ticket=++boardTicket,d=await get("boards",{page});if(ticket!==boardTicket)return;
 boardPage=page;$("boards").replaceChildren(...d.items.map(x=>opt(x.id,x.name+" (#"+x.id+", r"+x.revision+")")));
 if(editor?.board&&d.items.some(x=>x.id===editor.board.id))$("boards").value=editor.board.id;
 $("prev-board").disabled=page<=1;$("next-board").disabled=page*d.pageSize>=d.totalCount;
 $("load-board").disabled=!d.items.length;
}
async function challenges(page){
 const ticket=++challengeTicket,d=await get("challenges",{id,search:$("search").value.trim(),page});if(ticket!==challengeTicket)return;
 challengePage=page;d.items.forEach(c=>names.set(c.id,c.name));
 $("results").replaceChildren(...d.items.map(x=>opt(x.id,x.name+" (#"+x.id+")")));
 $("prev-challenge").disabled=page<=1;$("next-challenge").disabled=page*d.pageSize>=d.totalCount;
 $("search-info").textContent=d.totalCount+" épreuve(s) compatible(s). "+(d.totalCount?"Page "+page:"Créer une épreuve dans le catalogue.");
 if(selected)sequence(active());
}
function run(fn){return async()=>{try{await fn();}catch(e){status(e.message,true);}};}
$("prev-board").onclick=run(()=>boards(boardPage-1));$("next-board").onclick=run(()=>boards(boardPage+1));
$("load-board").onclick=run(async()=>{
 if(busy)return;
 if(dirty&&!confirm("Abandonner les modifications non enregistrées ?"))return;
 const boardId=$("boards").value;if(!boardId)return;
 busy=true;$("editor").inert=true;try{const d=await get("data",{id,boardId});busy=false;loadEditor(d);}finally{busy=false;$("editor").inert=false;}
});
$("filter").oninput=list;$("cells").onchange=()=>{selected=$("cells").value;renderCell();};
$("kind").onchange=()=>storeFields(true);
$("effect").onchange=()=>{
 const c=active();c.effect={code:$("effect").value,amount:null,categoryId:null,eventCode:null};
 cells.set(selected,c);mark();fillEffects(c);
};
for(const key of ["exhaustion","limit","amount","category","event","catalog"])$(key).oninput=()=>storeFields(false);
$("global-events").onchange=()=>{
 if(!editable())return;
 enabledEvents=Array.from($("global-events").selectedOptions).map(o=>parseRef(o.value));mark();
};
$("search-button").onclick=run(()=>challenges(1));
$("search").onkeydown=e=>{if(e.key==="Enter"){e.preventDefault();$("search-button").click();}};
$("prev-challenge").onclick=run(()=>challenges(challengePage-1));$("next-challenge").onclick=run(()=>challenges(challengePage+1));
$("add").onclick=()=>{
 if(!editable()||!$("results").value)return;
 const c=active();if(c.kind!=="Challenge")return;
 if(c.challengeIds.length>=30){status("30 épreuves maximum par case.",true);return;}
 c.challengeIds.push(Number($("results").value));cells.set(selected,c);mark();sequence(c);
};
$("submit").onclick=run(async()=>{
 if(!editable()||!editor.board)return;
 if(editor.needsRebase&&!$("confirm").checked){status("Confirmer la réassociation avant de sauvegarder.",true);return;}
 const token=root.querySelector('input[name="__RequestVerificationToken"]').value;
 const payload={idBoard:editor.board.id,expectedBoardRevision:editor.board.revision,expectedGameRevision:editor.game.draftRevision,
  expectedRevision:editor.saved?.revision??0,confirmRebase:$("confirm").checked,
  configuration:{cells:[...cells.values()],questBindings:[...bindings.values()],enabledEvents}};
 busy=true;$("submit").disabled=true;
 // Disable the whole editor during the write to prevent lost local changes.
 $("editor").inert=true;
 try{
  const form=new URLSearchParams({__RequestVerificationToken:token,payload:JSON.stringify(payload)});
  const r=await fetch(url("save",{id}),{method:"POST",body:form,credentials:"same-origin",headers:{Accept:"application/json"}});
  const data=await r.json().catch(()=>({}));if(!r.ok)throw Error(data.error??"HTTP "+r.status);
  busy=false;loadEditor(data);status("Brouillon fonctionnel enregistré.");
 }finally{busy=false;$("editor").inert=false;$("submit").disabled=editor.game.isArchived;}
});
window.addEventListener("beforeunload",e=>{if(dirty){e.preventDefault();e.returnValue="";}});
run(async()=>{
 categories=await get("categories");
 const d=await get("data",{id});loadEditor(d);
 await boards(1);await challenges(1);
})();
}

