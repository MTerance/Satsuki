// The same form is used for creation and the embedded settings panel.
export function initializeStudioSettings(host,onSaved=null){
 const form=host.querySelector("#boardDraftForm");if(!form)throw Error("Formulaire de réglages absent.");
 const list=form.querySelector("#questStages"),template=form.querySelector("#questStageTemplate");
 let saving=false;
 function reindex(){
  if(!list)return;
  const rows=[...list.querySelectorAll("[data-stage]")];
  rows.forEach((row,i)=>{
   row.querySelectorAll("[data-field]").forEach(input=>{
    const f=input.dataset.field;input.name=`Stages[${i}].${f}`;input.id=`Stages_${i}__${f}`;
    const label=row.querySelector(`[data-label="${f}"]`);if(label)label.htmlFor=input.id;
   });
   row.querySelector("[data-up]").disabled=i===0;row.querySelector("[data-down]").disabled=i===rows.length-1;
  });
 }
 function add(kind){
  const row=template.content.firstElementChild.cloneNode(true);
  const existing=new Set([...list.querySelectorAll('[data-field="Id"]')].map(e=>e.value));
  let n=1;while(existing.has(kind+"-"+n))n++;
  row.querySelector('[data-field="Id"]').value=kind+"-"+n;
  row.querySelector('[data-field="Kind"]').value=kind;
  row.querySelector('[data-field="Label"]').value=(kind==="collect"?"Collecte ":"Déblocage ")+n;
  list.appendChild(row);reindex();return row;
 }
 if(list&&template){
  form.querySelector("#addQuestStage").onclick=()=>add("collect").querySelector('[data-field="Label"]').focus();
  form.querySelector("#addQuestPair").onclick=()=>{add("collect");add("unlock").querySelector('[data-field="Label"]').focus();};
  list.addEventListener("click",event=>{
   const button=event.target.closest("button"),row=button?.closest("[data-stage]");if(!row)return;
   if(button.hasAttribute("data-remove")){if(confirm("Supprimer cette étape ? Une ancienne affectation devra éventuellement être retirée."))row.remove();}
   else if(button.hasAttribute("data-up")&&row.previousElementSibling)list.insertBefore(row,row.previousElementSibling);
   else if(button.hasAttribute("data-down")&&row.nextElementSibling)list.insertBefore(row.nextElementSibling,row);
   reindex();
  });
 }
 reindex();
 const snapshot=()=>JSON.stringify([...new FormData(form)].filter(([k])=>k!=="__RequestVerificationToken"));
 let base=snapshot();
 const dirtyText=form.querySelector("#gs-settings-dirty");
 const changed=()=>saving||snapshot()!==base;
 const reflect=()=>{if(dirtyText)dirtyText.textContent=changed()?"Modifications non enregistrées":"Réglages à jour";};
 for(const event of ["input","change","click"])form.addEventListener(event,reflect);
 reflect();
 const error=form.querySelector('[role="alert"]');
 form.addEventListener("submit",async event=>{
  reindex();
  if(!onSaved)return; // creation retains the regular MVC POST and validation.
  event.preventDefault();if(saving||!form.reportValidity())return;
  const body=new FormData(form);body.set("studio","true");
  saving=true;form.inert=true;error.textContent="Enregistrement…";
  try{
   const response=await fetch(form.action,{method:"POST",body,credentials:"same-origin",cache:"no-store"});
   const type=response.headers.get("content-type")??"";
   const d=type.includes("json")?await response.json():null;
   if(!response.ok||!d||!Number.isSafeInteger(d.revision))throw Error(d?.error??(response.status===409?"Conflit de révision : vos modifications sont conservées. Rechargez après les avoir notées.":"Enregistrement impossible (HTTP "+response.status+")."));
   form.querySelector('[name="ExpectedDraftRevision"]').value=d.revision;
   base=snapshot();error.textContent="Réglages enregistrés.";
   await onSaved(d);
  }catch(e){error.textContent=e.message;}
  finally{saving=false;form.inert=false;reflect();}
 });
 return {isDirty:changed,isBusy:()=>saving};
}
const create=document.getElementById("gs-create");
if(create)initializeStudioSettings(create);
