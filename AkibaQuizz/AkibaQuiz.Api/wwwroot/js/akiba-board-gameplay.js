import {StudioMap,validateStudioPlan,displayedKind} from './akiba-game-studio-map.js';
import {initializeStudioSettings} from './akiba-studio-settings.js';
import {initializeBoardRules} from './akiba-board-rules.js';
import {renderStudioReview} from './akiba-studio-review.js';
// Group by underlying QA/QCM, including wrapped challenges. A case never gets
// the same underlying question twice in generated sequences.
function bankIdentity(entry,id){
 return entry?.idQuestionAnswer!=null?"QA:"+entry.idQuestionAnswer:
  entry?.idQCMQuestion!=null?"QCM:"+entry.idQCMQuestion:"CH:"+id;
}
function buildBankDistribution(bankIds,entries,targetIds,otherCells,count,maxActivations,exhaustion,random=Math.random){
 if(!Number.isInteger(count)||count<2||count>30)throw Error("Choisir 2 à 30 épreuves par case.");
 if(maxActivations!==null&&(!Number.isInteger(maxActivations)||maxActivations<count||maxActivations>10000))
  throw Error("La limite d’activations doit être au moins égale à la séquence initiale (maximum 10000).");
 if(!["Bank","Neutral","Repeat"].includes(exhaustion))throw Error("Politique de fin inconnue.");
 if(!targetIds.length)throw Error("Sélectionner des cases.");
 const groups=new Map();
 for(const id of bankIds){
  const k=bankIdentity(entries.get(id),id);
  if(!groups.has(k))groups.set(k,[]);
  groups.get(k).push(id);
 }
 if(groups.size<count)throw Error("Banque insuffisante : "+groups.size+" questions distinctes pour "+count+" par case.");
 const usage=new Map([...groups.keys()].map(k=>[k,0]));
 for(const c of otherCells)for(const id of c.challengeIds){
  const k=bankIdentity(entries.get(id),id);if(usage.has(k))usage.set(k,usage.get(k)+1);
 }
 const rows=[];let reused=0;
 // Min-heap: balancing usage without re-sorting a 25k-entry bank per cell.
 const heap=[],less=(a,b)=>a.n<b.n||a.n===b.n&&a.tie<b.tie;
 function push(x){let i=heap.length;heap.push(x);while(i>0){const p=(i-1)>>1;if(!less(x,heap[p]))break;heap[i]=heap[p];i=p;}heap[i]=x;}
 function pop(){const first=heap[0],last=heap.pop();if(heap.length){let i=0;while(i*2+1<heap.length){let j=i*2+1;if(j+1<heap.length&&less(heap[j+1],heap[j]))j++;if(!less(heap[j],last))break;heap[i]=heap[j];i=j;}heap[i]=last;}return first;}
 for(const [k,n] of usage)push({k,n,tie:random()});
 for(const cellId of targetIds){
  const taken=[],challengeIds=[];
  for(let i=0;i<count;i++){
   const x=pop();if(x.n>0)reused++;
   const ids=groups.get(x.k);challengeIds.push(ids[Math.floor(random()*ids.length)]);
   taken.push({k:x.k,n:x.n+1,tie:random()});
  }
  for(const x of taken)push(x);
  rows.push({cellId,kind:"Challenge",challengeIds,exhaustion,maxActivations,effect:null});
 }
 return {rows,reused,distinct:groups.size};
}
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
let editor=null, savedCellStates=new Map(), cells=new Map(), bindings=new Map(), enabledEvents=[], selected=null, dirty=false, busy=false;
let boardPage=1, challengePage=1, boardTicket=0, challengeTicket=0, categories=[];
const names=new Map(),entries=new Map();
let bank=new Set(),bankConfigured=false,bankExhausted="Neutral",eventBankRefs=new Map();
let bankPage=1,bankListPage=1,bankTicket=0,preview=null,bankResult=[];
const el=(tag,txt)=>{const e=document.createElement(tag);if(txt!==undefined)e.textContent=txt;return e;};
const opt=(v,t)=>new Option(t,String(v));
function status(message,error=false){$("status").textContent=message;$("status").classList.toggle("text-danger",error);}
function url(key,params={}){const u=new URL(root.dataset[key],location.href);for(const [k,v] of Object.entries(params))if(v!==null&&v!==undefined)u.searchParams.set(k,v);return u;}
async function get(key,params={}){
 const r=await fetch(url(key,params),{credentials:"same-origin",headers:{Accept:"application/json"}});
 if(!r.ok){const d=await r.json().catch(()=>({}));throw Error(d.error??"HTTP "+r.status);}
 return r.json();
}
let pendingFocus=null, plan=null, planTicket=0, planKey='', tab='map', tool='select', inspectorMode='single', multi=new Set(), copied=null, history=[], future=[], lastState='', baseState='', newBoardDirty=false, quickPage=1;
const studio=new StudioMap($("map-host"),{
 select:(p,m)=>chooseCell(p,m),
 drop:(p,c)=>{try{if(!bank.has(c)||!editable()||!canConfigure(p))throw Error("Case ou épreuve non admissible.");chooseCell(p,false);addToCell([c]);}catch(e){status(e.message,true);}},
 message:status,imageState:m=>$("map-note").textContent=m,
 zoomLabel:t=>$("zoom").textContent=t,visibleCount:n=>$("visible").textContent=n+" cases"
});
function snapshot(){
 return JSON.stringify({cells:[...cells.values()],bindings:[...bindings.values()],enabledEvents,bank:[...bank],bankConfigured,bankExhausted,eventBank:[...eventBankRefs.values()]});
}
function updateDirty(){
 dirty=newBoardDirty||snapshot()!==baseState;
 $("dirty").textContent=dirty?"Non enregistré":"Enregistré";
 $("undo").disabled=!editable()||!history.length;$("redo").disabled=!editable()||!future.length;
}
function restore(state){
 const d=JSON.parse(state);
 cells=new Map(d.cells.map(c=>[c.cellId,c]));bindings=new Map(d.bindings.map(b=>[b.stageId,b]));
 enabledEvents=d.enabledEvents;bank=new Set(d.bank);bankConfigured=d.bankConfigured;bankExhausted=d.bankExhausted;
 eventBankRefs=new Map(d.eventBank.map(r=>[refValue(r),r]));
 lastState=state;invalidatePreview();list();orphans();renderCell();renderBank();stageRows();renderGlobal();renderEventSources();updateDirty();refreshVisual();
}
const sectionTabs=["settings","map","bank","events","quest","rules","controls"];
let activePanel=null,sectionBusy=false;
const external=t=>t==="settings"||t==="rules";
const sectionHelp={
 settings:["reglages","Définir le nombre de joueurs, les durées et les étapes Quest avant de configurer le plateau."],
 bank:["banque","Importer les questions ou les épreuves, puis enregistrer la banque avant de paramétrer les duels."],
 map:["plateau","Sélectionner un plateau, puis affecter des épreuves, des bonus, des malus ou des événements aux cases."],
 events:["evenements","Activer des événements hors case et vérifier leur source d’épreuves."],
 quest:["objectifs","Associer les étapes à des cases normales et utiliser un même jeton pour collecte et déblocage."],
 rules:["regles","Compléter les durées, objets, difficulté et source de duel. Les options avancées restent facultatives."],
 controls:["publication","Enregistrer les modifications, corriger les blocages et confirmer seulement ensuite la version officielle."]
};
function showTab(next){
 if(next==="quest"&&editor?.game.modeTag!=="AKIBA_QUEST")next="map";
 tab=next;
 const [anchor,advice]=sectionHelp[next];
 $("section-advice").textContent=advice;
 if(root.dataset.guide)$("section-guide").href=root.dataset.guide+"#"+anchor;
 if(next==="events"&&editor){renderGlobal();renderEventSources();}
 for(const t of sectionTabs){
  $("panel-"+t).hidden=t!==next;$("tab-"+t).setAttribute("aria-pressed",String(t===next));
 }
 if(root.dataset.settings){
  const local=!external(next)&&(next!=="controls"||dirty);
  $("board-details").hidden=!local;$("rebase").hidden=!local||!editor?.needsRebase;
  for(const key of ["submit","undo","redo"])$(key).hidden=!local;
  $("section-discard").hidden=!external(next);$("dirty").hidden=external(next);
  if(editor)$("game-name").textContent=editor.game.name;
 }
 if(next==="map"){studio.resize();refreshVisual();}
}

async function loadSection(next){
 const host=$("panel-"+next);host.replaceChildren(el("p","Chargement…"));activePanel=null;
 const response=await fetch(url(next),{credentials:"same-origin",cache:"no-store"});
 if(!response.ok)throw Error("Section indisponible (HTTP "+response.status+").");
 const html=await response.text();
 // Razor partial from this same-origin authenticated route; user values are Razor-escaped.
 const template=document.createElement("template");template.innerHTML=html;
 const expected=next==="settings"?"#boardDraftForm":"#board-rule-editor";
 if(!template.content.querySelector(expected))throw Error("Réponse inattendue. Vérifiez la connexion.");
 host.replaceChildren(template.content);
 if(next==="settings")activePanel=initializeStudioSettings(host,async()=>{
  try{const data=await get("data",{id});loadEditor(data);status("Réglages enregistrés. Vérifiez les cases si une réassociation est requise.");}
  catch(e){status("Réglages enregistrés, mais rechargement impossible. Actualisez Game Studio.",true);$("editor").inert=true;throw e;}
 });
 else {activePanel=initializeBoardRules(host.querySelector(expected));await activePanel.ready;}
}
async function refreshReview(){
 if(sectionBusy)return;
 if(dirty){
  $("review").replaceChildren(el("p","Modifications non enregistrées : seuls les contrôles locaux sont disponibles. Enregistrez les cases pour valider et publier."));
  $("local-controls").open=true;return;
 }
 sectionBusy=true;$("review-refresh").disabled=true;
 try{await renderStudioReview(root,$("review"),navigate,root.querySelector('input[name="__RequestVerificationToken"]').value,locked=>{sectionBusy=locked;$("review-refresh").disabled=locked;});}
 finally{sectionBusy=false;$("review-refresh").disabled=false;}
}
async function navigate(next,focusId=null,cellId=null){
 if(!sectionTabs.includes(next)||busy||sectionBusy||activePanel?.isBusy())return;
 if(next==="quest"&&editor?.game.modeTag!=="AKIBA_QUEST")return;
 if(["bank","events","quest"].includes(next)&&!editor?.board){status("Sélectionnez un plateau avant de configurer cette section.",true);return;}
 if(next!==tab){
  if(external(tab)&&activePanel?.isDirty()){status("Enregistrez les modifications de cette section avant de continuer, ou annulez-les explicitement.",true);return;}
  if(dirty&&external(next)){status("Enregistrez les cases avant de continuer : leurs modifications ne seront pas perdues.",true);return;}
  if(external(tab)){$("panel-"+tab).replaceChildren();activePanel=null;}
 }
 showTab(next);
 if(external(next)&&!activePanel){
  sectionBusy=true;
  try{await loadSection(next);}
  catch(e){$("panel-"+next).replaceChildren(el("p",e.message));status(e.message,true);}
  finally{sectionBusy=false;}
 }else if(next==="controls"){await refreshReview();}
 if(cellId&&next==="map"){
  const p=editor?.cells.find(x=>x.cellId===cellId);
  if(p){chooseCell(p,false);locate();}
  else status("Cette case n’existe plus sur le plateau. Vérifiez les affectations orphelines.",true);
 }
 if(focusId){if(focusId==="bg-orphans")$("local-controls").open=true;const target=document.getElementById(focusId);if(target){let details=target.closest?.("details");while(details){details.open=true;details=details.parentElement?.closest?.("details");}target.scrollIntoView?.({block:"center"});target.focus?.();}}
}

function setTool(t){
 tool=t;if(t!=="pan")inspectorMode=t==="multi"?"bulk":"single";
 if(t==="select"){multi.clear();invalidatePreview();if(editor)renderBulk();}
 for(const k of ["select","multi","pan"])$("tool-"+k).setAttribute("aria-pressed",String(k===t));
 $("inspector-cell").hidden=inspectorMode!=="single";$("inspector-bulk").hidden=inspectorMode!=="bulk";
 studio.setOptions({tool:t});if(editor)renderQuickBank();refreshVisual();
}
function chooseCell(p,m){
 if(!p||!editor)return;
 if(m){
  if(!editable()||!canConfigure(p)){status("Cette case ne peut pas recevoir une distribution.",true);return;}
  setTool("multi");if(multi.has(p.cellId))multi.delete(p.cellId);else multi.add(p.cellId);
  invalidatePreview();renderBulk();
 }else{
  selected=p.cellId;setTool("select");$("filter").value="";list();renderCell();
 }
 refreshVisual();
}
function distinctSources(c){
 const stored=(editor.cellIssues??[]).find(x=>x.cellId===c.cellId&&x.code==="DISTINCT_QUESTIONS");
 if(stored&&savedCellStates.get(c.cellId)===JSON.stringify(c)&&Number.isInteger(stored.actualCount))return stored.actualCount;
 return new Set(c.challengeIds.filter(id=>entries.has(id)).map(id=>bankIdentity(entries.get(id),id))).size;
}
function localWarnings(){
 const result=new Map();
 if(!editor)return result;
 const savedIssues=new Map();for(const issue of editor.cellIssues??[]){if(!savedIssues.has(issue.cellId))savedIssues.set(issue.cellId,[]);savedIssues.get(issue.cellId).push(issue);}
 for(const p of editor.cells){
  const c=cells.get(p.cellId);if(!c||c.kind==="Neutral")continue;
  const messages=[];
  if(!canConfigure(p))messages.push("Cette case spéciale doit rester neutre.");
  if(c.kind==="Challenge"){
   const count=distinctSources(c);
   if(count<2)messages.push(count+"/2 questions sources distinctes. Ajouter une autre question source.");
   if(c.exhaustion==="Bank"&&!bank.size)messages.push("La banque de renouvellement est vide.");
   if(c.maxActivations!==null&&c.maxActivations<c.challengeIds.length)
    messages.push("Limite d’activations : "+c.maxActivations+" / minimum "+c.challengeIds.length+".");
  }else if(!c.effect||c.effect.code==="CATALOG"&&!c.effect.catalog||["ADD_POINTS","LOSE_POINTS","FORCE_MOVEMENT","FORCE_DIFFICULTY"].includes(c.effect.code)&&!(c.effect.amount>0)||c.effect.code==="FORCE_CATEGORY"&&!c.effect.categoryId)
   messages.push("Configurer l’effet de cette case.");
  // Server-only reference errors remain visible for unchanged saved cells.
  if(savedCellStates.get(p.cellId)===JSON.stringify(c))
   for(const issue of savedIssues.get(p.cellId)??[])
    if(!["DISTINCT_QUESTIONS","ACTIVATION_LIMIT","CELL_SPECIAL"].includes(issue.code))messages.push(issue.message);
  if(messages.length)result.set(p.cellId,messages);
 }
 return result;
}
function goToWarning(direction){
 const ids=[...localWarnings().keys()];if(!ids.length)return;
 const i=ids.indexOf(selected);
 let next=i<0?(direction>0?ids[0]:ids.at(-1)):ids[(i+direction+ids.length)%ids.length];
 const p=editor.cells.find(x=>x.cellId===next);
 chooseCell(p,false);locate();
}
function refreshVisual(){
 if(!editor)return;
 const issues=localWarnings(),warning=new Set(issues.keys());
 $("overview-board").textContent=editor.board?.name??"À sélectionner";
 $("overview-challenges").textContent=String([...cells.values()].filter(c=>c.kind==="Challenge").length);
 $("overview-bank").textContent=String(bank.size);
 $("overview-events").textContent=String(enabledEvents.length);
 $("overview-errors").textContent=String(warning.size);
 $("event-count").textContent=enabledEvents.length+" activé(s)";
 studio.setVisual({mode:editor.game.modeTag,config:cells,selected:inspectorMode==="single"?selected:null,multi,preview:new Set(preview?.rows.map(r=>r.cellId)??[]),warning});
 $("multi-count").textContent=multi.size+" case(s) sélectionnée(s) — les filtres conservent la sélection";
 $("bank-badge").textContent=bank.size?"("+bank.size+")":"";
 $("issue-count").textContent=warning.size?"("+warning.size+" à compléter)":"";
 $("stats").textContent=editor.cells.length+" cases · "+[...cells.values()].filter(c=>c.kind==="Challenge").length+" cases Épreuve · "+bank.size+" épreuves en banque";
 $("local-warnings").textContent=warning.size?warning.size+" case(s) à compléter. Les autres contrôles sont effectués par le serveur.":"Aucun manque simple détecté localement (la validation serveur reste nécessaire).";
 $("warning-nav").hidden=!warning.size;
 const index=[...warning].indexOf(selected);
 $("warning-position").textContent=index>=0?"Case à corriger "+(index+1)+" / "+warning.size:warning.size+" case(s) à corriger";
 $("warning-prev").disabled=$("warning-next").disabled=!warning.size;
 const current=cells.get(selected),messages=issues.get(selected)??[];
 const details=$("cell-validation");details.hidden=!current||inspectorMode!=="single";
 details.replaceChildren();
 if(current?.kind==="Challenge"){
  const count=distinctSources(current);
  const label=el("p",count+" question(s) source(s) distincte(s) · minimum 2");
  label.className=count<2?"gs-warning":"gs-muted";details.append(label);
 }
 if(messages.length){
  const ul=el("ul");for(const m of messages)ul.append(el("li",m));details.append(ul);
 }
 details.classList.toggle("gs-warning",messages.length>0);
 details.hidden=details.hidden||current?.kind!=="Challenge"&&!messages.length;
 const host=$("cell-issue-list");host.replaceChildren();
 for(const [cellId,msg] of issues){
  const p=editor.cells.find(x=>x.cellId===cellId),row=el("li");
  const b=el("button",cellName(p));b.type="button";b.className="btn btn-sm btn-outline-primary";
  b.onclick=()=>navigate("map","bg-cell-title",cellId);
  row.append(b,el("span",msg.join(" ")));host.append(row);
 }
 $("copy").disabled=!editable()||!canConfigure(editor.cells.find(p=>p.cellId===selected));
 $("paste").disabled=$("copy").disabled||!copied;
 $("bulk-paste").disabled=!editable()||!copied||!multi.size;
 $("bank-to-case").disabled=!editable()||!canConfigure(editor.cells.find(p=>p.cellId===selected))||inspectorMode!=="single";
}
async function loadPlan(d){
 const key=d.board?d.board.id+"@"+d.board.revision:"";
 const ticket=++planTicket;
 if(key&&plan&&key===planKey){refreshVisual();return;}
 plan=null;planKey='';studio.clear();
 $("level").replaceChildren(opt("*","Tous niveaux"));$("type-filter").value="*";
 $("visible").textContent="";$("map-note").textContent=d.board?"Chargement du plan…":"Choisir un plateau.";
 if(!d.board)return;
 try{
  const result=await get("layout",{id:d.board.id});if(ticket!==planTicket)return;
  plan=validateStudioPlan(result,d);planKey=key;
  $("level").append(...plan.levels.map(l=>opt(l,l)));
  $("map-note").textContent="Coordonnées et connexions de la révision "+d.board.revision+".";
  studio.load(plan,url("map",{id:plan.board.idCapture}).href);refreshVisual();renderCell();if(pendingFocus===selected)locate();
 }catch(e){if(ticket===planTicket){$("map-note").textContent="Plan indisponible : "+e.message+" La liste des cases reste accessible.";}}
}
function renderChecks(id,notify=null){
 const select=$(id),host=$(id+"-cards");host.replaceChildren();
 let visible=0;
 for(const o of select.options){
  if(id==="global-events"){
   const filter=$("event-filter").value.trim().toLowerCase();
   if(filter&&!o.textContent.toLowerCase().includes(filter)||$("event-active").checked&&!o.selected)continue;
  }
  visible++;
  const row=el("label");row.className=id==="global-events"?"gs-event-card":"gs-choice";
  const cb=el("input");cb.type="checkbox";cb.checked=o.selected;cb.disabled=select.disabled||!editable();
  cb.onchange=()=>{o.selected=cb.checked;if(notify)notify();};
  if(id==="global-events"){
   const item=(editor.mechanics??[]).find(x=>refValue(x)===o.value);
   const desc=el("span");desc.append(el("strong",item?.name??o.textContent),el("small",item?(item.cellAllowed?"Hors case et sur case":"Hors case")+" · r"+item.revision:"Révision à revoir"));
   const note=el("small",item?.acceptsBank?(item.requiresBank?"Banque requise":"Banque utilisable") +" · minimum "+item.minimumBankSize:"Configuration du catalogue");
   note.className="gs-event-meta";desc.append(note);
   row.append(cb,desc);
  }else row.append(cb,el("span",o.textContent));host.append(row);
 }
 if(!visible)host.append(el("p","Aucun résultat."));
}
function renderQuickBank(){
 const q=$("quick-bank-filter").value.trim().toLowerCase(),a=[...bank].filter(n=>labelFor(n).toLowerCase().includes(q)).sort((x,y)=>labelFor(x).localeCompare(labelFor(y),"fr"));
 const pages=Math.max(1,Math.ceil(a.length/20));quickPage=Math.max(1,Math.min(pages,quickPage));
 const host=$("quick-bank-list");host.replaceChildren();
 for(const n of a.slice((quickPage-1)*20,quickPage*20)){
  const row=el("div");row.className="gs-bank-item";row.draggable=!!editable();
  row.ondragstart=e=>{e.dataTransfer.setData("application/x-akiba-challenge",String(n));e.dataTransfer.effectAllowed="copy";};
  const text=el("div");text.append(el("strong",names.get(n)??"Épreuve #"+n),el("small",(entries.get(n)?.typeCode??"Épreuve")+" · #"+n));
  const b=el("button","+");b.type="button";b.className="btn btn-sm btn-outline-primary";b.setAttribute("aria-label","Ajouter "+labelFor(n)+" à la case");b.disabled=!editable()||!canConfigure(editor.cells.find(p=>p.cellId===selected))||inspectorMode!=="single";b.onclick=run(async()=>addToCell([n]));
  row.append(text,b);host.append(row);
 }
 if(!a.length)host.append(el("p",bank.size?"Aucun résultat.":"La banque est vide. Utilisez Gérer pour importer des questions."));
 $("quick-bank-info").textContent=quickPage+"/"+pages+" · "+a.length;$("quick-bank-prev").disabled=quickPage<=1;$("quick-bank-next").disabled=quickPage>=pages;
}
function invalidatePreview(){
 preview=null;$("bulk-apply").disabled=true;$("bulk-preview-list").replaceChildren();$("bulk-summary").textContent="";refreshVisual();
}
function mark(){
 const refs=usedEvents();for(const k of eventBankRefs.keys())if(!refs.has(k))eventBankRefs.delete(k);
 const now=snapshot();
 if(now!==lastState){if(lastState)history.push(lastState);while(history.length>30||history.reduce((n,x)=>n+x.length,0)>8_000_000)history.shift();future=[];lastState=now;}
 invalidatePreview();updateDirty();refreshVisual();status("Modifications locales — enregistrer pour conserver.");
}
function remember(items){
 for(const x of items??[]){if(!Number.isSafeInteger(x.id))throw Error("Identifiant d’épreuve trop grand.");names.set(x.id,x.name);entries.set(x.id,x);}
}
function labelFor(id){return (names.get(id)??"Épreuve")+" (#"+id+")";}
function selectedValues(id){return Array.from($(id).selectedOptions).map(o=>o.value);}
function renderBank(){
 const q=$("bank-filter").value.trim().toLowerCase();
 const arr=[...bank].filter(x=>labelFor(x).toLowerCase().includes(q)).sort((a,b)=>labelFor(a).localeCompare(labelFor(b),"fr"));
 const pages=Math.max(1,Math.ceil(arr.length/50));bankListPage=Math.min(bankListPage,pages);
 $("bank-count").textContent="("+bank.size+")";
 $("bank-list").replaceChildren(...arr.slice((bankListPage-1)*50,bankListPage*50).map(x=>opt(x,labelFor(x))));
 $("bank-list-info").textContent=arr.length+" résultat(s) · "+bankListPage+"/"+pages;
 $("bank-list-prev").disabled=bankListPage<=1;$("bank-list-next").disabled=bankListPage>=pages;
 $("bank-exhausted").value=bankExhausted;
 for(const k of ["bank-add","bank-remove","bank-to-case","bank-exhausted","bulk-preview","bulk-all"])$(k).disabled=!editable();
 renderChecks("bank-list");renderQuickBank();refreshVisual();
}
function renderBulk(){
 const previous=multi;
 const options=editor.cells.filter(canConfigure).map(p=>opt(p.cellId,cellName(p)+" — "+kinds[(cells.get(p.cellId)??neutral(p.cellId)).kind]));
 $("bulk-cells").replaceChildren(...options);
 for(const o of options)o.selected=previous.has(o.value);
 $("bulk-cells").disabled=!editable();refreshVisual();
}
function usedEvents(){
 const refs=new Map();
 for(const c of cells.values())if(c.kind==="Event"&&c.effect?.catalog)refs.set(refValue(c.effect.catalog),c.effect.catalog);
 for(const r of enabledEvents)refs.set(refValue(r),r);
 return refs;
}
function renderEventSources(){
 const refs=usedEvents(),host=$("event-sources");host.replaceChildren();
 const distinct=new Set([...bank].filter(id=>entries.has(id)).map(id=>bankIdentity(entries.get(id),id))).size;
 $("event-bank-summary").textContent=bank.size+" épreuve(s) · "+distinct+" source(s) distincte(s) dans la banque locale.";
 for(const key of eventBankRefs.keys())if(!refs.has(key))eventBankRefs.delete(key);
 for(const [key,r] of refs){
  const item=(editor.mechanics??[]).find(x=>refValue(x)===key);
  if(!item?.acceptsBank)continue;
  const row=el("div");row.className="gs-source-card";
  const cb=el("input");cb.type="checkbox";cb.className="form-check-input";cb.checked=eventBankRefs.has(key);
  cb.disabled=!editable();cb.setAttribute("aria-label","Utiliser la banque pour "+item.name);
  const label=el("label");label.append(el("strong",item.name),el("small","Utiliser la banque du jeu · minimum "+item.minimumBankSize+" source(s)"));
  const note=el("small",distinct<item.minimumBankSize?"Banque à compléter ("+distinct+"/"+item.minimumBankSize+")":item.requiresBank?"Source banque requise":"Banque disponible");note.className=distinct<item.minimumBankSize?"gs-source-warning":"gs-muted";
  cb.onchange=()=>{if(cb.checked)eventBankRefs.set(key,r);else eventBankRefs.delete(key);mark();};
  cb.id="bg-event-source-"+r.code+"-"+r.revision;label.htmlFor=cb.id;
  row.append(cb,label,note);host.append(row);
 }
 if(!host.children.length)host.append(el("p","Aucun événement sélectionné n’utilise une source de banque configurable."));
}
async function searchBank(page){
 const ticket=++bankTicket,source=$("bank-source").value||"questions",search=$("bank-search").value.trim();
 const params=source==="questions"?{text:search,kind:$("bank-kind").value||"All",categoryId:$("bank-category").value||null,page,pageSize:50}:{id,search,page};
 const d=await get(source,params);
 if(ticket!==bankTicket)return;
 if(d.items.some(x=>!Number.isSafeInteger(x.id)))throw Error("Identifiant de question trop grand.");
 bankPage=page;bankResult=d.items;
 if(source==="challenges")remember(d.entries??d.items);
 $("bank-results").replaceChildren(...d.items.map((x,i)=>opt(i,source==="questions"?x.question+" — "+x.type+" #"+x.id:x.name+" (#"+x.id+")"+(bank.has(x.id)?" · dans la banque":""))));
 renderChecks("bank-results");
 $("bank-search-info").textContent=d.totalCount+" résultat(s) · page "+page;
 $("bank-prev").disabled=page<=1;$("bank-next").disabled=page*d.pageSize>=d.totalCount;
}
function changeBankSource(){
 const raw=$("bank-source").value==="questions";
 $("bank-kind").disabled=!raw;$("bank-category").disabled=!raw;
 bankResult=[];$("bank-results").replaceChildren();renderChecks("bank-results");return searchBank(1);
}
function addToBank(ids){
 const next=new Set([...bank,...ids]);
 if(next.size>25000)throw Error("Banque limitée à 25 000 épreuves.");
 bank=next;bankConfigured=true;mark();renderBank();
}
function addToCell(ids){
 if(!editable()||!canConfigure(editor.cells.find(x=>x.cellId===selected)))throw Error("Choisir une case admissible.");
 const c=active(),old=c.kind==="Challenge"?c.challengeIds:[];
 if(c.kind!=="Neutral"&&c.kind!=="Challenge")throw Error("Changer explicitement le type de la case avant d’ajouter des épreuves.");
 const next=[...new Set([...old,...ids])];
 if(next.length===old.length&&c.kind==="Challenge"){status("Ces épreuves sont déjà dans la séquence.");return;}
 if(next.length>30)throw Error("30 épreuves maximum par case.");
 cells.set(selected,{...c,kind:"Challenge",challengeIds:next,effect:null,exhaustion:c.kind==="Neutral"&&bank.size?"Bank":c.exhaustion});
 mark();list();renderCell();renderBulk();
}

function neutral(cellId){return {cellId,kind:"Neutral",challengeIds:[],exhaustion:"Neutral",maxActivations:null,effect:null};}
function active(){return cells.get(selected)??neutral(selected);}
function editable(){return editor&&!!editor.board&&!editor.game.isArchived&&!busy;}
function canConfigure(p){return p&&p.role!=="Start"&&!(p.role==="Finish"&&editor.game.modeTag==="AKIBA_QUEST");}
function cellName(p){return (p.label?.trim()||"Case n° "+(editor.cells.indexOf(p)+1))+" · "+({Normal:"Normale",Start:"Départ",Finish:"Arrivée"}[p.role]??p.role);}
function list(){
 const q=$("filter").value.trim().toLowerCase();
 const arr=editor.cells.filter(p=>[p.label,p.cellId,p.role,p.surfaceId].some(s=>s.toLowerCase().includes(q)));
 $("cells").replaceChildren(...arr.map(p=>opt(p.cellId,cellName(p)+" — "+kinds[(cells.get(p.cellId)??neutral(p.cellId)).kind])));
 $("cells").value=selected??"";
 renderBulk();
}
function orphans(){
 const host=$("orphans");host.replaceChildren();
 const current=new Set(editor.cells.map(x=>x.cellId));
 for(const [key,c] of cells){
  if(current.has(key))continue;
  const row=el("div");row.append(el("p","Affectation orpheline ("+kinds[c.kind]+") — la case a été supprimée du plateau."));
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
 renderMechanicChoices();
}
function renderMechanicChoices(){
 const host=$("mechanic-cards"),select=$("catalog");host.replaceChildren();
 for(const option of select.options){
  const b=el("button",option.textContent);b.type="button";b.className="gs-mechanic-choice";
  b.setAttribute("aria-pressed",String(option.value===select.value));
  b.disabled=!editable()||!canConfigure(editor.cells.find(p=>p.cellId===selected));
  b.onclick=()=>{select.value=option.value;storeFields(false);renderMechanicChoices();};
  host.append(b);
 }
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
 $("global-events").disabled=!editable();renderChecks("global-events",()=>$("global-events").onchange());
}
function sequence(c){
 const host=$("ordered");host.replaceChildren();$("sequence-count").textContent="("+c.challengeIds.length+"/30)";
 c.challengeIds.forEach((v,i)=>{
  const li=el("li",names.has(v)?names.get(v)+" (#"+v+")":"Épreuve #"+v);
  for(const [label,action,disabled] of [
    ["↑",()=>{[c.challengeIds[i-1],c.challengeIds[i]]=[c.challengeIds[i],c.challengeIds[i-1]];},i===0],
    ["↓",()=>{[c.challengeIds[i+1],c.challengeIds[i]]=[c.challengeIds[i],c.challengeIds[i+1]];},i===c.challengeIds.length-1],
    ["Retirer",()=>c.challengeIds.splice(i,1),false]
  ]){
   const b=el("button",label);b.type="button";b.className="btn btn-sm btn-outline-secondary ms-2";b.disabled=disabled||!editable()||!canConfigure(editor.cells.find(p=>p.cellId===selected));
   b.onclick=()=>{action();cells.set(selected,c);mark();sequence(c);};li.append(b);
  }host.append(li);
 });
}
function renderCell(){
 const p=editor.cells.find(x=>x.cellId===selected);
 $("fields").hidden=!p;
 $("cell-title").textContent=p?cellName(p):"Sélectionner une case";
 $("bank-to-case").textContent=p?"Ajouter à "+(p.label||cellName(p)):"Ajouter à la case sélectionnée";
 const pos=plan?.cells.find(x=>x.cellId===selected);
 $("cell-position").textContent=pos?pos.level+" · "+pos.surfaceName+" · XYZ "+[pos.position.x,pos.position.y,pos.position.z].map(v=>v.toFixed(2)).join(" / "):"";
 renderQuickBank();refreshVisual();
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
 if(!selected||!editable()||!canConfigure(editor.cells.find(p=>p.cellId===selected)))return;
 const prev=active(), kind=$("kind").value;
 if(reset&&prev.kind!==kind&&prev.kind!=="Neutral"&&!confirm("Remplacer la configuration actuelle de cette case ?")){$("kind").value=prev.kind;return;}
 const c=kind===prev.kind?prev:{...neutral(selected),kind};
 c.kind=kind;
 if(reset&&kind==="Challenge"&&prev.kind!=="Challenge"&&bank.size)c.exhaustion="Bank";
 if(kind==="Neutral"){cells.delete(selected);mark();list();renderCell();renderEventSources();return;}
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
 cells.set(selected,c);mark();list();if(reset)renderCell();renderEventSources();
}
function stageRows(){
 $("quest").hidden=editor.game.modeTag!=="AKIBA_QUEST";const host=$("stages");host.replaceChildren();
 const valid=new Set(editor.questStages.map(s=>s.id));
 for(const s of editor.questStages){
  const b=bindings.get(s.id), row=el("article");row.className="gs-stage-card";
  const label=el("h3",(s.kind==="collect"?"Collecte : ":"Déblocage : ")+(s.label||s.id));label.className=s.kind==="collect"?"gs-stage-collect":"gs-stage-unlock";
  const col1=el("div");col1.className="gs-stage-field";const sel=el("select");sel.className="form-select";sel.setAttribute("aria-label","Case de "+(s.label||s.id));
  const options=editor.cells.filter(p=>p.role==="Normal");
  sel.append(opt("","Non affectée"),...options.map(p=>opt(p.cellId,cellName(p))));
  if(b&&!options.some(p=>p.cellId===b.cellId))sel.append(opt(b.cellId,"Case absente ou spéciale : "+b.cellId));
  sel.value=b?.cellId??"";col1.append(sel);
  const col2=el("div");col2.className="gs-stage-field";const token=el("input");token.className="form-control";token.maxLength=64;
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
 const same=editor?.board?.id===d.board?.id,oldSelected=selected;
 editor=d;savedCellStates=new Map((d.saved?.configuration.cells??[]).map(c=>[c.cellId,JSON.stringify(c)]));cells=new Map((d.saved?.configuration.cells??[]).map(c=>[c.cellId,c]));
 bindings=new Map((d.saved?.configuration.questBindings??[]).map(b=>[b.stageId,b]));
 enabledEvents=d.saved?.configuration.enabledEvents??[];
 const savedBank=d.saved?.configuration.questionBank;
 bank=new Set(savedBank?.challengeIds??[]);bankConfigured=!!savedBank;bankExhausted=savedBank?.whenExhausted??"Neutral";
 eventBankRefs=new Map((d.saved?.configuration.eventBankReferences??[]).map(r=>[refValue(r),r]));
 remember(d.bankEntries);bankListPage=1;invalidatePreview();
 selected=same&&d.cells.some(c=>c.cellId===oldSelected)?oldSelected:d.cells[0]?.cellId??null;
 multi.clear();copied=null;history=[];future=[];newBoardDirty=!!d.board&&(!d.saved||d.saved.idBoard!==d.board.id)&&!!d.saved;
 $("current").textContent=(d.board?d.board.name+" · Plateau #"+d.board.id+" · révision "+d.board.revision:"Aucun plateau sélectionné")
  +(d.finishCellId?" · Arrivée "+(d.cells.find(c=>c.cellId===d.finishCellId)?.label||d.finishCellId):"")+" · Jeu révision "+d.game.draftRevision+" · "+(d.saved?"Brouillon fonctionnel révision "+d.saved.revision:"Nouveau brouillon");
 const cellMessages=new Set((d.cellIssues??[]).map(x=>x.message));
 $("issues").replaceChildren(...d.issues.filter(x=>!cellMessages.has(x)).map(x=>el("li",x)));
 $("rebase").hidden=!d.needsRebase;$("confirm").checked=false;
 $("editor").hidden=false;
 if(root.dataset.settings)for(const t of ["bank","events","quest"])$("tab-"+t).disabled=!d.board;
 $("submit").disabled=d.game.isArchived||!d.board;
 $("board-details").open=!d.board;$("tab-quest").hidden=d.game.modeTag!=="AKIBA_QUEST";$("finish-legend").hidden=d.game.modeTag!=="AKIBA_QUEST";
 list();orphans();renderCell();stageRows();renderGlobal();renderBank();renderEventSources();
 lastState=baseState=snapshot();updateDirty();setTool("select");showTab(root.dataset.settings?tab:(same?tab:"map"));loadPlan(d);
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
 challengePage=page;remember(d.entries??d.items);
 $("results").replaceChildren(...d.items.map(x=>opt(x.id,x.name+" (#"+x.id+")")));
 $("prev-challenge").disabled=page<=1;$("next-challenge").disabled=page*d.pageSize>=d.totalCount;
 renderChecks("results");
 $("search-info").textContent=d.totalCount+" épreuve(s) compatible(s). "+(d.totalCount?"Page "+page:"Créer une épreuve dans le catalogue.");
 if(selected)sequence(active());
}
function run(fn){return async()=>{try{await fn();}catch(e){status(e.message,true);}};}
$("prev-board").onclick=run(()=>boards(boardPage-1));$("next-board").onclick=run(()=>boards(boardPage+1));
$("load-board").onclick=run(async()=>{
 if(busy)return;
 if(dirty&&!confirm("Abandonner les modifications non enregistrées ?"))return;
 const boardId=$("boards").value;if(!boardId)return;
 busy=true;$("editor").inert=true;try{const d=await get("data",{id,boardId});busy=false;loadEditor(d);newBoardDirty=!!d.board&&(!d.saved||d.saved.idBoard!==d.board.id);updateDirty();await changeBankSource();}finally{busy=false;$("editor").inert=false;}
});
$("filter").oninput=list;$("cells").onchange=()=>{const p=editor.cells.find(c=>c.cellId===$("cells").value);if(p){chooseCell(p,false);locate();}};
$("kind").onchange=()=>storeFields(true);
$("effect").onchange=()=>{
 if(!editable()||!canConfigure(editor.cells.find(p=>p.cellId===selected)))return;
 const c=active();c.effect={code:$("effect").value,amount:null,categoryId:null,eventCode:null};
 cells.set(selected,c);mark();fillEffects(c);renderEventSources();
};
for(const key of ["exhaustion","limit","amount","category","event","catalog"])$(key).oninput=()=>storeFields(false);
$("global-events").onchange=()=>{
 if(!editable())return;
 enabledEvents=Array.from($("global-events").selectedOptions).map(o=>parseRef(o.value));mark();renderEventSources();
 if($("event-active").checked)renderGlobal();
};
$("event-filter").oninput=$("event-active").onchange=()=>renderGlobal();
$("search-button").onclick=run(()=>challenges(1));
$("search").onkeydown=e=>{if(e.key==="Enter"){e.preventDefault();$("search-button").click();}};
$("prev-challenge").onclick=run(()=>challenges(challengePage-1));$("next-challenge").onclick=run(()=>challenges(challengePage+1));
$("add").onclick=run(async()=>{
 if(!editable())return;
 const ids=selectedValues("results").map(Number);
 if(ids.length)addToCell(ids);
});
$("bank-source").onchange=run(changeBankSource);
$("bank-find").onclick=run(()=>searchBank(1));
$("bank-search").onkeydown=e=>{if(e.key==="Enter"){e.preventDefault();$("bank-find").click();}};
$("bank-prev").onclick=run(()=>searchBank(bankPage-1));$("bank-next").onclick=run(()=>searchBank(bankPage+1));
$("bank-all").onclick=()=>{for(const o of $("bank-results").options)o.selected=true;renderChecks("bank-results");};
$("bank-filter").oninput=()=>{bankListPage=1;renderBank();};
$("bank-list-prev").onclick=()=>{bankListPage--;renderBank();};
$("bank-list-next").onclick=()=>{bankListPage++;renderBank();};
$("bank-exhausted").onchange=()=>{if(editable()){bankExhausted=$("bank-exhausted").value;bankConfigured=true;mark();}};
$("bank-add").onclick=run(async()=>{
 if(!editable())return;
 const items=selectedValues("bank-results").map(i=>bankResult[Number(i)]).filter(Boolean);
 if(!items.length)throw Error("Sélectionner des questions ou épreuves.");
 if($("bank-source").value==="challenges"){addToBank(items.map(x=>x.id));return;}
 if(bank.size+items.length>25000)throw Error("Capacité de la banque dépassée.");
 if(!confirm("Créer ou réutiliser "+items.length+" épreuve(s) dans le catalogue partagé ? La banque sera enregistrée ensuite avec le brouillon."))return;
 busy=true;$("editor").inert=true;
 try{
  const token=root.querySelector('input[name="__RequestVerificationToken"]').value;
  const form=new URLSearchParams({__RequestVerificationToken:token,payload:JSON.stringify({questions:items.map(x=>({kind:x.type,id:x.id}))})});
  const r=await fetch(url("quick",{id}),{method:"POST",body:form,credentials:"same-origin",headers:{Accept:"application/json"}});
  const data=await r.json().catch(()=>({}));if(!r.ok)throw Error(data.error??"HTTP "+r.status);
  remember(data);busy=false;addToBank(data.map(x=>x.id));
  const created=data.filter(x=>x.created).length;
  status(created+" épreuve(s) créée(s), "+(data.length-created)+" réutilisée(s). Enregistrer le brouillon pour conserver la banque.");
 }finally{busy=false;$("editor").inert=false;renderBank();}
});
$("bank-remove").onclick=run(async()=>{
 if(!editable())return;
 const ids=selectedValues("bank-list").map(Number);
 if(!ids.length)return;
 if(!confirm("Retirer ces références de la banque ? Les épreuves du catalogue et les séquences de cases ne seront pas supprimées."))return;
 for(const id of ids)bank.delete(id);
 bankConfigured=true;mark();renderBank();
});
$("bank-to-case").onclick=run(async()=>{
 const ids=selectedValues("bank-list").map(Number);if(ids.length){addToCell(ids);showTab("map");}
});
$("bulk-all").onclick=()=>{
 if(!editable())return;
 multi=new Set(editor.cells.filter(p=>canConfigure(p)&&(cells.get(p.cellId)??neutral(p.cellId)).kind==="Neutral").map(p=>p.cellId));
 invalidatePreview();renderBulk();
};
$("bulk-cells").oninput=()=>{multi=new Set(selectedValues("bulk-cells"));invalidatePreview();refreshVisual();};
 for(const key of ["bulk-count","bulk-limit","bulk-exhaustion","bulk-replace"])$(key).oninput=()=>{invalidatePreview();refreshVisual();};
$("bulk-preview").onclick=run(async()=>{
 if(!editable())return;
 invalidatePreview();
 const target=selectedValues("bulk-cells").filter(v=>canConfigure(editor.cells.find(x=>x.cellId===v)));
 if(!$("bulk-replace").checked&&target.some(v=>(cells.get(v)??neutral(v)).kind!=="Neutral"))
  throw Error("Le remplacement des cases déjà configurées doit être explicitement autorisé.");
 preview=buildBankDistribution([...bank],entries,target,[...cells.values()].filter(c=>!target.includes(c.cellId)),
  Number($("bulk-count").value),number("bulk-limit"),$("bulk-exhaustion").value);
 $("bulk-summary").textContent=preview.rows.length+" cases · "+preview.rows.reduce((n,c)=>n+c.challengeIds.length,0)+" affectations · "+preview.reused+" réutilisations de questions déjà affectées à une autre case.";
 $("bulk-preview-list").replaceChildren(...preview.rows.slice(0,100).map(c=>el("li",cellName(editor.cells.find(p=>p.cellId===c.cellId))+" : "+c.challengeIds.map(labelFor).join(" / "))));
 $("bulk-apply").disabled=false;refreshVisual();
});
$("bulk-apply").onclick=run(async()=>{
 if(!editable()||!preview)return;
 const plan=preview.rows;
 if(!confirm("Appliquer "+plan.length+" séquences aux cases choisies ?"))return;
 for(const c of plan)cells.set(c.cellId,c);
 mark();list();renderCell();renderEventSources();
 status("Distribution appliquée au brouillon local. Enregistrer pour la conserver.");
});
$("submit").onclick=run(async()=>{
 if(!editable()||!editor.board)return;
 if(editor.needsRebase&&!$("confirm").checked){status("Confirmer la réassociation avant de sauvegarder.",true);return;}
 const token=root.querySelector('input[name="__RequestVerificationToken"]').value;
 const payload={idBoard:editor.board.id,expectedBoardRevision:editor.board.revision,expectedGameRevision:editor.game.draftRevision,
  expectedRevision:editor.saved?.revision??0,confirmRebase:$("confirm").checked,
  configuration:{cells:[...cells.values()],questBindings:[...bindings.values()],enabledEvents,
   ...(bankConfigured?{questionBank:{challengeIds:[...bank],whenExhausted:bankExhausted}}:{}),
   ...(eventBankRefs.size?{eventBankReferences:[...eventBankRefs.values()]}:{})}};
 // Remove stale source bindings only when their associated event is removed.
 if(![payload.idBoard,payload.expectedBoardRevision,payload.expectedGameRevision,payload.expectedRevision,
   ...bank,...payload.configuration.cells.flatMap(c=>c.challengeIds)].every(Number.isSafeInteger))
  throw Error("Identifiant ou révision trop grand pour cet éditeur.");
 const refs=usedEvents();if(payload.configuration.eventBankReferences)
  payload.configuration.eventBankReferences=payload.configuration.eventBankReferences.filter(r=>refs.has(refValue(r)));
 busy=true;$("submit").disabled=true;
 // Disable the whole editor during the write to prevent lost local changes.
 $("editor").inert=true;
 try{
  const form=new FormData();form.append("__RequestVerificationToken",token);form.append("payload",JSON.stringify(payload));
  const r=await fetch(url("save",{id}),{method:"POST",body:form,credentials:"same-origin",headers:{Accept:"application/json"}});
  const data=await r.json().catch(()=>({}));if(!r.ok)throw Error(data.error??"HTTP "+r.status);
  busy=false;loadEditor(data);status("Brouillon fonctionnel enregistré.");
  if(root.dataset.settings&&tab==="controls")await refreshReview();
 }finally{busy=false;$("editor").inert=false;$("submit").disabled=editor.game.isArchived||!editor.board;}
});
function locate(){
 const p=plan?.cells.find(c=>c.cellId===selected);if(!p){pendingFocus=selected;return;}pendingFocus=null;
 $("level").value=p.level;$("type-filter").value="*";studio.setOptions({level:p.level,kind:"*"});studio.focus(selected);
}
$("warning-prev").onclick=()=>goToWarning(-1);$("warning-next").onclick=()=>goToWarning(1);
for(const t of sectionTabs)$("tab-"+t).onclick=()=>root.dataset.settings?navigate(t):showTab(t);
if(root.dataset.settings){
 $("review-refresh").onclick=refreshReview;
 $("configure-steps").onclick=()=>navigate("settings","addQuestPair");
 $("section-discard").onclick=run(async()=>{
  if(sectionBusy||activePanel?.isBusy()||!external(tab))return;
  if(activePanel?.isDirty()&&!confirm("Annuler les modifications non enregistrées de cette section ?"))return;
  sectionBusy=true;try{await loadSection(tab);status("Section rechargée.");}finally{sectionBusy=false;}
 });
}
for(const t of ["select","multi","pan"])$("tool-"+t).onclick=()=>setTool(t);
$("go-bank").onclick=()=>showTab("bank");
$("level").onchange=() => studio.setOptions({level:$("level").value});
$("type-filter").onchange=()=>studio.setOptions({kind:$("type-filter").value});
$("labels").onchange=()=>studio.setOptions({labels:$("labels").checked});
$("links").onchange=()=>studio.setOptions({links:$("links").checked});
$("marker").oninput=()=>studio.setOptions({radius:Number($("marker").value)});
$("fit").onclick=()=>studio.fit();$("minus").onclick=()=>studio.zoom(.8);$("plus").onclick=()=>studio.zoom(1.25);$("focus").onclick=locate;
$("quick-bank-filter").oninput=()=>{quickPage=1;renderQuickBank();};
$("quick-bank-prev").onclick=()=>{quickPage--;renderQuickBank();};$("quick-bank-next").onclick=()=>{quickPage++;renderQuickBank();};
$("bulk-visible").onclick=()=>{
 if(!editable()||!plan)return;
 multi=new Set(plan.cells.filter(p=>canConfigure(p)&&(cells.get(p.cellId)??neutral(p.cellId)).kind==="Neutral"&&($("level").value==="*"||p.level===$("level").value)&&["*","Neutral"].includes($("type-filter").value)).map(p=>p.cellId));invalidatePreview();renderBulk();
};
$("bulk-clear").onclick=()=>{multi.clear();invalidatePreview();renderBulk();};
$("copy").onclick=()=>{if(editable()&&canConfigure(editor.cells.find(p=>p.cellId===selected))){copied=JSON.parse(JSON.stringify(active()));refreshVisual();status("Configuration copiée (sans position ni objectif Quest).");}};
$("paste").onclick=run(async()=>{
 if(!copied||!editable()||!canConfigure(editor.cells.find(p=>p.cellId===selected)))return;
 if(active().kind!=="Neutral"&&!confirm("Remplacer la configuration de cette case ?"))return;
 const c={...JSON.parse(JSON.stringify(copied)),cellId:selected};
 if(c.kind==="Neutral")cells.delete(selected);else cells.set(selected,c);
 mark();list();renderCell();renderEventSources();
});
$("bulk-paste").onclick=run(async()=>{
 if(!copied||!editable()||!multi.size)return;
 const target=[...multi].filter(x=>canConfigure(editor.cells.find(p=>p.cellId===x)));
 if(!target.length)return;
 if(target.some(x=>(cells.get(x)??neutral(x)).kind!=="Neutral")&&!$("bulk-replace").checked)throw Error("Autoriser explicitement le remplacement.");
 if(!confirm("Coller la configuration sur "+target.length+" cases ?"))return;
 for(const cellId of target){const c={...JSON.parse(JSON.stringify(copied)),cellId};if(c.kind==="Neutral")cells.delete(cellId);else cells.set(cellId,c);}
 mark();list();renderCell();renderEventSources();
});
$("undo").onclick=()=>{if(editable()&&history.length){future.push(lastState);restore(history.pop());status("Modification annulée localement.");}};
$("redo").onclick=()=>{if(editable()&&future.length){history.push(lastState);restore(future.pop());status("Modification rétablie localement.");}};
window.addEventListener("beforeunload",e=>{if(dirty||busy||sectionBusy||activePanel?.isDirty()){e.preventDefault();e.returnValue="";}});
run(async()=>{
 categories=await get("categories");
 $("bank-category").replaceChildren(opt("","Toutes"),...categories.map(x=>opt(x.id,x.name)));
 const d=await get("data",{id});loadEditor(d);
 await boards(1);await challenges(1);if(d.board)await changeBankSource();
 if(root.dataset.settings){
  const requested=new URL(location.href).searchParams.get("section");if(sectionTabs.includes(requested))await navigate(requested);
 }
})();
}
