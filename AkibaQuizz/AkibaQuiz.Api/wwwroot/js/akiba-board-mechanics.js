const root=document.getElementById("board-mechanic-catalog");
if(root){
const $=id=>document.getElementById("gm-"+id);
const el=(tag,txt)=>{const e=document.createElement(tag);if(txt!==undefined)e.textContent=txt;return e;};
const opt=(v,t)=>new Option(t,String(v));
const fam={Object:"Objet",Bonus:"Bonus",Malus:"Malus",Event:"Événement"};
const sources={Cell:"Case",Manual:"GM manuel",Random:"Aléatoire",TurnStart:"Début de tour",TurnEnd:"Fin de tour"};
const metrics={TurnNumber:"Numéro du tour",RemainingSeconds:"Temps restant (s)",PlayerCount:"Nombre de joueurs",ActiveScore:"Score actif",ScoreGap:"Écart de score",EligiblePlayers:"Joueurs admissibles"};
const operators={Eq:"=",Gte:"≥",Lte:"≤"};
let catalog={types:[],items:[]},current=null,dirty=false,busy=false,numberInputs=[],sourceInputs=[],conditionRows=[];
function status(message,error=false){$("status").textContent=message;$("status").classList.toggle("text-danger",error);}
function url(key,params={}){const u=new URL(root.dataset[key],location.href);for(const [k,v] of Object.entries(params))u.searchParams.set(k,v);return u;}
async function req(key,params={},body){
 const r=await fetch(url(key,params),{method:body?"POST":"GET",body,credentials:"same-origin",headers:{Accept:"application/json"}});
 const d=await r.json().catch(()=>({}));if(!r.ok)throw Error(d.error??"HTTP "+r.status);return d;
}
function mark(){dirty=true;status("Modifications non enregistrées.");}
function canLeave(){return !busy&&(!dirty||confirm("Abandonner les modifications non enregistrées ?"));}
function key(s){return s.kind+"|"+s.type;}
function spec(){return catalog.types.find(x=>key(x)===$("type").value);}
function list(){
 const q=$("filter").value.trim().toLowerCase(),family=$("family").value;
 const visible=catalog.items.filter(d=>(!family||d.kind===family)&&[d.name,d.code].some(s=>s.toLowerCase().includes(q)));
 const options=visible.map(d=>opt(d.code,fam[d.kind]+" · "+d.name+" · "+(d.isArchived?"Archivée":d.isSelectable?"Prête":"À compléter")+" · r"+d.revision));
 $("items").replaceChildren(...options);$("items").value=current?.code??"";
 $("count").textContent=visible.length+" variante(s)";
 const host=$("cards");host.replaceChildren();
 for(const d of visible){
  const button=el("button");button.type="button";button.className="gs-library-card";button.dataset.kind=d.kind;
  button.setAttribute("aria-pressed",String(d.code===current?.code));
  const top=el("span");top.className="gs-library-top";top.append(el("small",fam[d.kind]),el("small",d.isArchived?"Archivée":d.isSelectable?"Prête":"À compléter"));
  const modes=(d.configuration.modeTags??[]).map(t=>t==="AKIBA_RUSH"?"Rush":"Quest").join(" · ");
  button.append(top,el("strong",d.name),el("small",modes+" · r"+d.revision));
  button.onclick=()=>{$("items").value=d.code;$("items").onchange();};host.append(button);
 }
 if(!visible.length)host.append(el("p","Aucune variante pour ces filtres."));
}
function nums(s,cfg){
 numberInputs=[];const host=$("numbers");host.replaceChildren();
 for(const n of s.numbers){
  const wrap=el("div");wrap.className="col-md-6";const input=el("input");
  input.type="number";input.className="form-control";input.min=n.minimum;input.max=n.maximum;input.step="1";
  input.value=cfg?cfg.numbers[n.key]??"":n.defaultValue;input.id="gm-number-"+n.key;
  const label=el("label",n.label);label.htmlFor=input.id;wrap.append(label,input);host.append(wrap);numberInputs.push([n.key,input]);input.oninput=mark;
 }
}
function select(entries,value){
 const s=el("select");s.className="form-select";s.append(...Object.entries(entries).map(([v,t])=>opt(v,t)));s.value=value;return s;
}
function addCondition(c={metric:"TurnNumber",operator:"Gte",value:1}){
 if(conditionRows.length>=10){status("10 conditions maximum.",true);return;}
 const row=el("div");row.className="d-flex flex-wrap gap-2 mb-2";
 const m=select(metrics,c.metric),op=select(operators,c.operator),v=el("input");
 m.setAttribute("aria-label","Métrique");op.setAttribute("aria-label","Comparaison");v.setAttribute("aria-label","Seuil");
 m.style.maxWidth="15rem";op.style.maxWidth="5rem";v.type="number";v.step="1";v.value=c.value;v.className="form-control";v.style.maxWidth="9rem";
 const del=el("button","Retirer");del.type="button";del.className="btn btn-outline-danger btn-sm";
 const record={row,m,op,v};conditionRows.push(record);row.append(m,op,v,del);$("conditions").append(row);
 m.onchange=op.onchange=v.oninput=mark;del.onclick=()=>{conditionRows=conditionRows.filter(r=>r!==record);row.remove();mark();};
}
function syncChance(){
 const isRandom=sourceInputs.some(([k,e])=>k==="Random"&&e.checked);
 $("chance").disabled=!isRandom;if(!isRandom)$("chance").value="";
 else if(!$("chance").value)$("chance").value="10";
}
function trigger(s,t){
 $("trigger").hidden=s.kind!=="Event";sourceInputs=[];conditionRows=[];$("conditions").replaceChildren();
 if(s.kind!=="Event")return;
 const host=$("sources");host.replaceChildren();
 for(const [k,label] of Object.entries(sources)){
  const inp=el("input");inp.type="checkbox";inp.checked=(t?.sources??(s.manualOnly?["Manual"]:s.cellOnly?["Cell"]:["Cell","Manual"])).includes(k);
  inp.disabled=s.manualOnly||s.cellOnly;const wrap=el("label");wrap.append(inp,document.createTextNode(" "+label));host.append(wrap);
  sourceInputs.push([k,inp]);inp.onchange=()=>{syncChance();mark();};
 }
 $("scope").value=s.fixedScope??t?.scope??"Board";$("scope").disabled=!!s.fixedScope;
 $("mascot").value=t?.mascot??"Satsuki";$("chance").value=t?.randomChancePercent??"";
 $("cooldown").value=t?.cooldownTurns??2;$("limit").value=t?.maxOccurrences??"";
 $("announcement").value=t?.announcement??s.label+" !";$("logic").value=t?.logic??"All";
 for(const c of t?.conditions??[])addCondition(c);
 $("advanced-conditions").open=!!t?.conditions?.length;
 syncChance();
}
function renderType(cfg){
 const s=spec();if(!s)return;
 $("type-description").textContent=s.description;
 nums(s,cfg);
 $("challenge-field").hidden=s.maxChallenges===0;
 $("challenge-label").textContent="Identifiants d'épreuves ("+s.minChallenges+"–"+s.maxChallenges+", séparés par des virgules)";
 $("challenges").value=(cfg?.challengeIds??[]).join(", ");
 $("category-field").hidden=s.maxCategories===0;
 $("category-label").textContent="Identifiants de catégories ("+s.minCategories+"–"+s.maxCategories+", séparés par des virgules)";
 $("categories").value=(cfg?.categoryIds??[]).join(", ");
 trigger(s,cfg?.trigger);
}
function open(d){
 current=d;
 $("empty").hidden=true;$("editor").hidden=false;$("history-items").replaceChildren();
 $("history").disabled=!d;$("revision").textContent=d?"Révision "+d.revision:"Nouvelle variante";
 $("issues").replaceChildren(...(d?.issues??[]).map(x=>el("li",x)));$("issues").hidden=!(d?.issues?.length);
 $("type").replaceChildren(...catalog.types.map(s=>opt(key(s),fam[s.kind]+" · "+s.label)));
 if(d)$("type").value=key(d);
 else if($("family").value){const s=catalog.types.find(x=>x.kind===$("family").value);if(s)$("type").value=key(s);}
 $("type").disabled=!!d;$("code").disabled=!!d;$("code").value=d?.code??"";$("name").value=d?.name??"";
 $("description").value=d?.description??"";$("rush").checked=d?d.configuration.modeTags.includes("AKIBA_RUSH"):true;
 $("quest").checked=d?d.configuration.modeTags.includes("AKIBA_QUEST"):true;$("archived").checked=d?.isArchived??false;
 renderType(d?.configuration);dirty=false;list();status(d?"Mécanique chargée.":"Créer une variante.");
}
function integer(input,nullable=false){
 if(input.value===""&&nullable)return null;
 if(input.value===""||!Number.isSafeInteger(Number(input.value)))throw Error("Valeur entière requise.");
 return Number(input.value);
}
function ids(input){
 if(!input.value.trim())return [];
 const arr=input.value.split(",").map(x=>x.trim());
 if(arr.some(x=>!/^\d+$/.test(x)||!Number.isSafeInteger(Number(x))||Number(x)<=0))throw Error("Identifiants numériques positifs, séparés par des virgules.");
 return arr.map(Number);
}
function payload(){
 const s=spec(),numbers={};for(const [k,input] of numberInputs)if(input.value!=="")numbers[k]=integer(input);
 const modeTags=[];if($("rush").checked)modeTags.push("AKIBA_RUSH");if($("quest").checked)modeTags.push("AKIBA_QUEST");
 let t=null;
 if(s.kind==="Event"){
  const chosen=sourceInputs.filter(([k,e])=>e.checked).map(([k])=>k);
  t={sources:chosen,scope:$("scope").value,mascot:$("mascot").value,announcement:$("announcement").value,
   cooldownTurns:integer($("cooldown")),maxOccurrences:integer($("limit"),true),
   randomChancePercent:chosen.includes("Random")?integer($("chance")):null,logic:$("logic").value,
   conditions:conditionRows.map(({m,op,v})=>({metric:m.value,operator:op.value,value:integer(v)}))};
 }
 return {expectedRevision:current?.revision??0,kind:s.kind,type:s.type,name:$("name").value,description:$("description").value,
  isArchived:$("archived").checked,configuration:{modeTags,numbers,challengeIds:ids($("challenges")),categoryIds:ids($("categories")),trigger:t}};
}
function run(fn){return async()=>{try{await fn();}catch(e){status(e.message,true);}};}
$("items").onchange=()=>{const id=$("items").value;if(!canLeave()){list();return;}const d=catalog.items.find(x=>x.code===id);if(d)open(d);};
$("family").onchange=$("filter").oninput=list;
$("new").onclick=()=>{if(canLeave())open(null);};
$("type").onchange=()=>{renderType(null);mark();};
for(const id of ["code","name","description","rush","quest","archived","challenges","categories","scope","mascot","chance","cooldown","limit","announcement","logic"])
 $(id).oninput=mark;
$("add-condition").onclick=()=>{addCondition();mark();};
$("save").onclick=run(async()=>{
 if(busy)return;
 const code=$("code").value.trim().toUpperCase(),data=payload();
 if(!/^[A-Z0-9][A-Z0-9_]{0,63}$/.test(code))throw Error("Code invalide.");
 const token=root.querySelector('input[name="__RequestVerificationToken"]').value;
 busy=true;$("editor").inert=true;
 try{
  const d=await req("save",{code},new URLSearchParams({__RequestVerificationToken:token,payload:JSON.stringify(data)}));
  const i=catalog.items.findIndex(x=>x.code===d.code);if(i<0)catalog.items.push(d);else catalog.items[i]=d;
  catalog.items.sort((a,b)=>a.kind.localeCompare(b.kind)||a.name.localeCompare(b.name));open(d);status("Mécanique enregistrée (r"+d.revision+").");
 }finally{busy=false;$("editor").inert=false;}
});
$("history").onclick=run(async()=>{
 if(!current||busy)return;const code=current.code,items=await req("history",{code});if(current?.code!==code)return;
 const host=$("history-items");host.replaceChildren();
 for(const row of items){
  const details=el("details"), summary=el("summary","r"+row.revision+" — "+row.atUtc+" — "+row.actorType+" / "+row.actorId);
  let snapshot;try{snapshot=JSON.stringify(JSON.parse(row.snapshotJson),null,2);}catch{snapshot=row.snapshotJson;}
  const pre=el("pre",snapshot);pre.style.whiteSpace="pre-wrap";details.append(summary,pre);host.append(details);
 }
});
window.addEventListener("beforeunload",e=>{if(dirty){e.preventDefault();e.returnValue="";}});
run(async()=>{catalog=await req("data");list();status(catalog.items.length+" mécaniques.");})();
}
