// All values from the server are rendered as text, never HTML.
export function correctionTarget(issue,mode){
 if(mode==="ARCADE"){
  if(issue.code==="GAME_STRUCTURE"){
   const msg=issue.message??"";
   if(/joueur/i.test(msg))return ["settings","gameMinimumPlayers"];
   if(/durée|seconde/i.test(msg))return ["settings","gameSessionTime"];
   if(/\bnom\b/i.test(msg))return ["settings","gameName"];
   return ["rounds","gameRounds"];
  }
  if(issue.section==="Questions"&&/QUESTION.*(?:MISSING|REFERENCE)/.test(issue.code??"")){
   const ref=(issue.message??"").match(/(QA|QCM) #([0-9]+)/);
   return ref?["rounds","gameRounds",(ref[1]==="QA"?"QuestionAnswer":"QCM")+":"+ref[2]]:["rounds","gameRounds"];
  }
  return null;
 }
 const text=issue.message??"",section=issue.section??"";
 if(issue.code==="CELL_MISSING")return ["controls","bg-orphans"];
 if(issue.cellId)return ["map","bg-cell-title",issue.cellId];
 if(/Définir au moins une étape|Prévoir les étapes de collecte/i.test(text))return ["settings","addQuestPair"];
 if(/étape.*(?:affectée|absente)|jeton|Étape .*choisir/i.test(text))return ["quest","bg-stages"];
 if(/Durée de session/i.test(text))return ["settings","SessionTimeLimitSeconds"];
 if(/durée.*tour/i.test(text)&&section==="Règles"&&!/délai/i.test(text))return ["settings","TurnTimeLimitSeconds"];
 if(/pool d.objets/i.test(text))return ["rules","br-objects"];
 if(/Difficulté de référence/i.test(text))return ["rules","br-difficulty"];
 if(/^Banque\s*:/i.test(text))return ["bank","bg-bank-search"];
 if(/^Événement/i.test(text))return ["events","bg-global-events-cards"];
 if(/Délai de lancer/i.test(text))return ["rules","br-roll"];
 if(/choix d.embro?nchement/i.test(text)||/embranchement/i.test(text))return ["rules","br-junction"];
 if(/Temps de réponse/i.test(text))return ["rules","br-response"];
 if(/Temps d.interception/i.test(text))return ["rules","br-interception"];
 if(/^Duels\s*:.*banque/i.test(text))return ["bank","bg-bank-search"];
 if(/duels/i.test(text)&&section==="Règles")return ["rules","br-duel-source"];
 if(/récompenses d.arrivée/i.test(text))return ["rules","br-arrival-rewards"];
 if(section==="Règles")return ["rules","br-status"];
 if(section==="Banque")return ["bank","bg-bank-search"];
 if(section==="Événements")return ["events","bg-global-events-cards"];
 if(section==="Cases"||section==="Plateau"||section==="Révisions")return ["map","bg-board-details"];
 return null; // Shared catalogues are not silently edited as part of this game.
}
function element(tag,text,cls){const node=document.createElement(tag);if(text!=null)node.textContent=text;if(cls)node.className=cls;return node;}
function button(text,handler,cls="btn btn-outline-secondary"){const b=element("button",text,cls);b.type="button";b.onclick=handler;return b;}
export async function renderStudioReview(root,host,navigate,token,setBusy=()=>{}){
 host.replaceChildren(element("p","Validation du brouillon enregistré…","gs-muted"));
 const request=async(url,options={})=>{
  const response=await fetch(url,{credentials:"same-origin",cache:"no-store",...options});
  const data=await response.json().catch(()=>null);
  if(!response.ok||!data)throw Error(data?.error??"Validation impossible (HTTP "+response.status+").");
  return data;
 };
 const showError=e=>host.replaceChildren(element("p",e.message,"gs-warning"));
 try{
  const {report,history}=await request(root.dataset.publication);
  if(!report||String(report.gameId)!==root.dataset.id||!Array.isArray(history))throw Error("Rapport non conforme au jeu courant.");
  if(root.dataset.mode==="ARCADE"&&String(report.gameRevision)!==root.dataset.revision)throw Error("Ce brouillon a changé dans un autre écran. Rechargez le Game Studio avant de publier.");
  host.replaceChildren();
  const top=element("section",null,"gs-review-summary gs-form-card");
  top.append(element("h3",report.isAlreadyPublished?"Déjà publié":report.canPublish?"Prêt à publier":"Publication bloquée"),
    element("p","Brouillon r"+report.gameRevision,"gs-muted"));
  const grid=element("div",null,"gs-stat-grid");
  const stats=report.statistics;
  const metrics=[[stats.questionCount,"Questions"]];
  if(root.dataset.mode!=="ARCADE")metrics.push([stats.challengeCount,"Épreuves"],[stats.cellCount,"Cases"]);
  metrics.push([stats.assetCount,"Ressources"],[report.issues.filter(x=>x.severity==="Error").length,"Blocages"]);
  for(const [v,label] of metrics){
   const card=element("div",null,"gs-stat");card.append(element("strong",String(v)),element("small",label));grid.append(card);
  }
  top.append(grid);host.append(top);
  for(const severity of ["Error","Warning"]){
   const issues=report.issues.filter(i=>i.severity===severity);if(!issues.length)continue;
   const section=element("section",null,"gs-form-card");
   section.append(element("h3",(severity==="Error"?"Erreurs bloquantes":"Avertissements")+" ("+issues.length+")"));
   for(const issue of issues){
    const row=element("div",null,"gs-issue "+(severity==="Error"?"gs-issue-error":""));
    const desc=element("div");desc.append(element("strong",issue.section),element("p",issue.message));row.append(desc);
    const target=correctionTarget(issue,root.dataset.mode);
    if(target)row.append(button("Corriger",()=>navigate(...target),"btn btn-sm btn-outline-primary"));
    else row.append(element("small","Catalogue partagé ou contrôle technique"));
    section.append(row);
   }
   host.append(section);
  }
  if(report.canPublish&&!report.isAlreadyPublished){
   const card=element("section",null,"gs-form-card");card.append(element("h3","Publication officielle"));
   const label=element("label",null,"gs-check");const check=element("input");check.type="checkbox";
   label.append(check,document.createTextNode("Confirmer la publication de la version "+((report.latest?.version??0)+1)));
   const feedback=element("p",null,"gs-muted");
   const publish=button("Publier",async()=>{
    if(!check.checked||publish.disabled)return;
    publish.disabled=true;check.disabled=true;setBusy(true);feedback.textContent="Publication en cours…";
    const body=new FormData();body.set("__RequestVerificationToken",token);body.set("expectedFingerprint",report.fingerprint);body.set("confirm","true");body.set("studio","true");
    try{const d=await request(root.dataset.publish,{method:"POST",body});
     feedback.textContent=d.created?"Version "+d.version+" publiée.":"Version déjà publiée.";
     await renderStudioReview(root,host,navigate,token,setBusy);
    }catch(e){feedback.textContent=e.message+" Relancez la validation avant de réessayer.";}
    finally{setBusy(false);}
   },"btn btn-primary");
   publish.disabled=true;check.onchange=()=>publish.disabled=!check.checked;
   card.append(label,publish,feedback);host.append(card);
  }
  const versions=element("section",null,"gs-form-card");versions.append(element("h3","Historique des versions"));
  if(!history.length)versions.append(element("p","Aucune version officielle."));
  for(const item of history){
   const row=element("div",null,"gs-issue");row.append(element("span","Version "+item.version+" · brouillon r"+item.gameRevision+" · "+item.publishedAtUtc));
   const link=element("a","JSON","btn btn-sm btn-outline-secondary");const u=new URL(root.dataset.download,location.href);u.searchParams.set("version",item.version);link.href=u.href;row.append(link);versions.append(row);
  }
  host.append(versions);
 }catch(e){showError(e);}
}
