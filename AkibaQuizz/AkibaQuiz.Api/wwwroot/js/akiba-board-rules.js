export function initializeBoardRules(root){
    if(!root)throw Error("Éditeur de règles absent.");
    const $=id=>document.getElementById("br-"+id);
    const form=$("form");
    let editor=null, draft=null, names=new Map(), page=1, total=0, search="", loading=false, saving=false, baseline=null;
    const element=(tag,txt,cls)=>{
        const el=document.createElement(tag);if(txt!==undefined)el.textContent=txt;
        if(cls)el.className=cls;return el;
    };
    function status(message,error=false){
        $("status").textContent=message;
        $("status").classList.toggle("text-danger",error);
    }
    function button(label,handler){
        const b=element("button",label,"btn btn-sm btn-outline-secondary");
        b.type="button";b.addEventListener("click",handler);return b;
    }
    function set(id,v){$(id).value=v??"";}
    function number(id){const v=$(id).value;return v===""?null:Number(v);}
    function label(id){return names.get(id)??("Épreuve #"+id+" (non disponible)");}
    async function request(url,options={}){
        const response=await fetch(url,{credentials:"same-origin",cache:"no-store",...options});
        let data;
        try{data=await response.json();}catch{data=null;}
        if(!response.ok)throw new Error(data?.error??data?.detail??("HTTP "+response.status));
        if(!data)throw new Error("Réponse serveur inattendue. Vérifier la connexion.");
        return data;
    }
    function renderObjects(){
        $("objects").replaceChildren();$("stale-objects").replaceChildren();
        const choices=editor.objectChoices;
        for(const x of choices){
            const div=element("div",undefined,"gs-object-tile");
            const l=element("label",undefined,"gs-object-card");
            const input=element("input",undefined,"form-check-input");
            input.type="checkbox";
            input.checked=draft.inventory.objectPool.some(r=>r.code===x.code&&r.revision===x.revision);
            input.addEventListener("change",()=>{
                const pool=draft.inventory.objectPool.filter(r=>r.code!==x.code);
                if(input.checked){
                    if(pool.length>=100){status("100 variantes maximum.",true);input.checked=false;return;}
                    pool.push({code:x.code,revision:x.revision});
                }
                draft.inventory.objectPool=pool;renderObjects();
            });
            const desc=element("span");desc.append(element("strong",x.name),element("small",x.code+" · r"+x.revision));
            l.append(input,desc);
            div.append(l);$("objects").append(div);
        }
        for(const r of draft.inventory.objectPool.filter(r=>!choices.some(x=>x.code===r.code&&x.revision===r.revision))){
            const row=element("div",undefined,"d-flex align-items-center gap-2 mt-2");
            row.append(element("span",r.code+" r"+r.revision+" — référence obsolète ou indisponible","text-warning"),
                button("Retirer",()=>{draft.inventory.objectPool=draft.inventory.objectPool.filter(x=>x.code!==r.code);renderObjects();}));
            $("stale-objects").append(row);
        }
    }
    function renderDuel(){
        $("duel-pool").replaceChildren();
        const bank=$("duel-source").value==="Bank";
        $("duel-pool").hidden=bank;
        $("duel-source-info").textContent=bank?(editor.gameBankAvailable?editor.gameBankCount+" épreuves dans la banque enregistrée.":"Enregistrer d’abord une banque non vide et valide."):"Sélectionner les épreuves spécifiques ci-dessous.";
        $("add-duel").disabled=bank||loading||!$("choices").value;
        if(bank)return;
        for(const id of draft.duels.challengeIds){
            const li=element("li",undefined,"d-flex align-items-center gap-2 mb-1");
            li.append(element("span",label(id)+" (#"+id+")"),
                button("Retirer",()=>{draft.duels.challengeIds=draft.duels.challengeIds.filter(x=>x!==id);renderDuel();}));
            $("duel-pool").append(li);
        }
        if(!draft.duels.challengeIds.length)$("duel-pool").append(element("li","Aucune épreuve sélectionnée.","small"));
    }
    function renderRewards(){
        $("rewards").replaceChildren();
        for(const r of draft.economy.challengeRewards){
            const row=element("tr");
            row.append(element("td",label(r.challengeId)+" (#"+r.challengeId+")"));
            for(const [key,min,max,required,lbl] of [
                ["difficulty",1,10,false,"Niveau"],["multiplierPercent",1,1000,true,"Multiplicateur"],
                ["speedBonusPoints",1,100000,false,"Bonus rapidité"],["speedBonusWindowSeconds",1,3600,false,"Fenêtre rapidité"]]){
                const cell=element("td");
                const input=element("input",undefined,"form-control form-control-sm");
                input.type="number";input.min=String(min);input.max=String(max);input.step="1";input.required=required;
                input.setAttribute("aria-label",lbl+" – épreuve #"+r.challengeId);
                input.value=r[key]??"";
                input.addEventListener("input",()=>{r[key]=input.value===""?null:Number(input.value);});
                cell.append(input);row.append(cell);
            }
            const action=element("td");
            action.append(button("Retirer",()=>{
                draft.economy.challengeRewards=draft.economy.challengeRewards.filter(x=>x.challengeId!==r.challengeId);renderRewards();
            }));
            row.append(action);$("rewards").append(row);
        }
        if(!draft.economy.challengeRewards.length){
            const row=element("tr");const cell=element("td","Aucune surcharge : barème commun.","small");
            cell.colSpan=6;row.append(cell);$("rewards").append(row);
        }
    }
    function renderArrivalRewards(){
        $("arrival-rewards").replaceChildren();
        const values=draft.questProgress?.arrivalRewardsByRank??[];
        // If a game's player limit was reduced, show historical extra ranks too;
        // the administrator must clear them explicitly before saving.
        const count=Math.max(editor.maximumPlayers,values.length);
        for(let i=0;i<count;i++){
            const div=element("div",undefined,"col-md-3");
            const l=element("label","Rang "+(i+1)+(i>=editor.maximumPlayers?" (hors limite)":""));
            l.htmlFor="br-arrival-"+i;
            const input=element("input",undefined,"form-control");
            input.id="br-arrival-"+i;input.type="number";input.min=i===0?"1":"0";input.max="100000";input.step="1";
            input.value=values[i]??"";div.append(l,input);$("arrival-rewards").append(div);
        }
    }
    function arrivalValues(){
        const fields=$("arrival-rewards").querySelectorAll("input");
        const values=Array.from(fields,x=>x.value===""?null:Number(x.value));
        while(values.length&&values.at(-1)===null)values.pop();
        if(values.some(x=>x===null))throw new Error("Renseigner les rangs d'arrivée Quest sans trou.");
        return values;
    }
    function finaleState(){
        $("threshold").disabled=!$("finale").checked||editor?.game.modeTag!=="AKIBA_RUSH";
    }
    function render(data){
        editor=data;draft=JSON.parse(JSON.stringify(data.configuration));
        names=new Map(data.challengeChoices.map(x=>[x.id,x.name]));
        const rush=data.game.modeTag==="AKIBA_RUSH";
        const show=v=>v??"non défini";
        $("context").textContent=(rush?"Akiba Rush":"Akiba Quest")+" · "+data.minimumPlayers+"–"+data.maximumPlayers+
            " joueurs · session "+show(data.sessionTimeLimitSeconds)+" s · tour "+show(data.turnTimeLimitSeconds)+
            " s · jeu r"+data.game.draftRevision+" · plateau "+(data.board?.name??"non affecté")+
            " r"+show(data.board?.revision)+" · cases r"+show(data.gameplayRevision)+" · règles r"+(data.saved?.revision??0);
        $("issues").replaceChildren(...data.issues.map(x=>element("li",x)));
        if($("issue-total"))$("issue-total").textContent=data.issues.length?"("+data.issues.length+")":"— aucun signalement";
        if($("diagnostics"))$("diagnostics").open=data.issues.length>0;
        set("dice",draft.movement.diceFaces);
        set("roll",draft.turns.rollTimeoutSeconds);set("junction",draft.turns.junctionTimeoutSeconds);
        set("response",draft.turns.challengeTimeoutSeconds);set("interception",draft.turns.interceptionTimeoutSeconds);
        set("points",draft.economy.pointsPerDifficultyLevel);set("difficulty",draft.economy.defaultDifficulty);
        set("duel-source",draft.duels.source??"Specific");
        set("duel-penalty",draft.duels.loserPenaltyPoints);set("duel-multiplier",draft.duels.rewardMultiplierPercent);
        $("rush").hidden=!rush;
        $("finale").checked=rush&&Boolean(draft.rushFinale?.enabled);
        set("threshold",rush?draft.rushFinale?.advantageThresholdPoints:null);finaleState();
        $("victory").textContent=rush?"Rush : maximum de points à l'expiration du temps, aucune case d'arrivée ni victoire anticipée par les points.":
            "Quest : passage sur l'arrivée après collecte et déblocage. Le chronomètre reste prioritaire ; gains dégressifs par rang d'arrivée.";
        $("quest").hidden=rush;
        if(!rush)renderArrivalRewards();else $("arrival-rewards").replaceChildren();
        $("ranking").textContent=rush?"Classement : points, puis duels remportés seuls, puis bonnes réponses. La finale détaillée sera résolue par Ciel.":
            "Les objectifs restent dans Réglages du jeu et Configuration des cases. Les règles finales de classement et le comportement après l'arrivée restent à préciser.";
        $("rebase-row").hidden=!data.needsRebase;$("rebase").checked=false;
        $("editable").disabled=!data.canSave;
        renderObjects();renderDuel();renderRewards();
        baseline=data.canSave?JSON.stringify(makePayload()):null;reflect();
    }
    function pageButtons(){
        $("prev").disabled=loading||page<=1;
        $("next").disabled=loading||page*50>=total;
        $("find").disabled=loading;
        $("add-duel").disabled=loading||!$("choices").value||$("duel-source").value==="Bank";
        $("add-reward").disabled=loading||!$("choices").value;
    }
    async function find(target,term){
        if(loading||!editor?.canSave)return;
        loading=true;pageButtons();
        try{
            const url=new URL(root.dataset.challenges,location.href);
            url.searchParams.set("page",String(target));
            if(term)url.searchParams.set("search",term);else url.searchParams.delete("search");
            const data=await request(url);
            // IDs must be exactly representable in the browser; reject anything else rather than corrupting a reference.
            if(data.items.some(x=>!Number.isSafeInteger(x.id)))throw new Error("Identifiant d'épreuve trop grand pour cet éditeur.");
            total=data.totalCount;page=data.page;search=term;
            $("choices").replaceChildren();
            for(const x of data.items){
                names.set(x.id,x.name);
                const option=element("option",x.name+" (#"+x.id+")");option.value=String(x.id);$("choices").append(option);
            }
            $("page").textContent="Page "+page+" · "+total+" résultat(s)";
        }catch(e){status(e.message,true);}
        finally{loading=false;pageButtons();}
    }
    $("choices").addEventListener("change",pageButtons);
    $("find").addEventListener("click",()=>find(1,$("search").value.trim()));
    $("prev").addEventListener("click",()=>find(page-1,search));
    $("next").addEventListener("click",()=>find(page+1,search));
    $("duel-source").addEventListener("change",()=>{renderDuel();pageButtons();});
    $("add-duel").addEventListener("click",()=>{
        if($("duel-source").value==="Bank")return;
        const id=Number($("choices").value);
        if(!Number.isSafeInteger(id)||id<=0||draft.duels.challengeIds.includes(id))return;
        if(draft.duels.challengeIds.length>=100){status("100 épreuves de duel maximum.",true);return;}
        draft.duels.challengeIds.push(id);renderDuel();
    });
    $("add-reward").addEventListener("click",()=>{
        const id=Number($("choices").value);
        if(!Number.isSafeInteger(id)||id<=0||draft.economy.challengeRewards.some(x=>x.challengeId===id))return;
        if(draft.economy.challengeRewards.length>=2000){status("2000 barèmes maximum.",true);return;}
        draft.economy.challengeRewards.push({challengeId:id,difficulty:null,multiplierPercent:100,speedBonusPoints:null,speedBonusWindowSeconds:null});
        renderRewards();if($("advanced-rewards"))$("advanced-rewards").open=true;
    });
    $("finale").addEventListener("change",finaleState);
    function makePayload(){
        const rush=editor.game.modeTag==="AKIBA_RUSH";
        return {expectedGameRevision:editor.game.draftRevision,expectedBoardId:editor.board.id,
            expectedBoardRevision:editor.board.revision,expectedGameplayRevision:editor.gameplayRevision,
            expectedRevision:editor.saved?.revision??0,confirmRebase:$("rebase").checked,
            configuration:{
                movement:{diceFaces:number("dice")},
                turns:{rollTimeoutSeconds:number("roll"),junctionTimeoutSeconds:number("junction"),
                    challengeTimeoutSeconds:number("response"),interceptionTimeoutSeconds:number("interception")},
                inventory:draft.inventory,
                economy:{pointsPerDifficultyLevel:number("points"),defaultDifficulty:number("difficulty"),
                    challengeRewards:draft.economy.challengeRewards},
                duels:{loserPenaltyPoints:number("duel-penalty"),rewardMultiplierPercent:number("duel-multiplier"),
                    ...($("duel-source").value==="Bank"?{source:"Bank",challengeIds:[]}:{challengeIds:draft.duels.challengeIds})},
                rushFinale:rush?{enabled:$("finale").checked,advantageThresholdPoints:$("finale").checked?number("threshold"):null}:null,
                questProgress:rush?null:{arrivalRewardsByRank:arrivalValues()}
            }};
    }
    function isDirty(){if(saving)return true;if(!editor?.canSave||baseline===null)return false;try{return JSON.stringify(makePayload())!==baseline;}catch{return true;}}
    function reflect(){if($("dirty"))$("dirty").textContent=isDirty()?"Modifications non enregistrées":editor?.saved?"Règles enregistrées":"Règles à enregistrer";}
    for(const event of ["input","change","click"])form.addEventListener(event,reflect);
    form.addEventListener("submit",async event=>{
        event.preventDefault();
        if(saving||!editor?.canSave)return;
        // A collapsed advanced section must not hide an invalid required field.
        for(const invalid of form.querySelectorAll(":invalid")){
            let details=invalid.closest?.("details");
            while(details){details.open=true;details=details.parentElement?.closest?.("details");}
        }
        if(!form.reportValidity())return;
        if(editor.needsRebase&&!$("rebase").checked){status("Confirmer la réassociation avant d'enregistrer.",true);return;}
        if(loading){status("Attendre la fin de la recherche.",true);return;}
        let payload;
        try{payload=makePayload();}catch(e){status(e.message,true);return;}
        // Revisions and IDs are JSON numbers in the API; do not silently round.
        if(![payload.expectedGameRevision,payload.expectedBoardId,payload.expectedBoardRevision,
            payload.expectedGameplayRevision,payload.expectedRevision,...payload.configuration.duels.challengeIds,
            ...payload.configuration.economy.challengeRewards.map(x=>x.challengeId),
            ...payload.configuration.inventory.objectPool.map(x=>x.revision)].every(Number.isSafeInteger)){
            status("Identifiant ou révision trop grand pour cet éditeur.",true);return;
        }
        saving=true;$("editable").disabled=true;
        const body=new FormData();
        body.set("__RequestVerificationToken",form.querySelector('input[name="__RequestVerificationToken"]').value);
        body.set("payload",JSON.stringify(payload));status("Enregistrement…");
        try{
            const data=await request(root.dataset.save,{method:"POST",body});
            render(data);status("Règles enregistrées · révision "+data.saved.revision+".");
            if(data.canSave)await find(page,search);
        }catch(e){status(e.message,true);}
        finally{saving=false;$("editable").disabled=!editor?.canSave;reflect();}
    });
    const ready=(async()=>{
        try{
            const data=await request(root.dataset.data);render(data);
            status(data.canSave?"Règles chargées.":"Lecture seule : enregistrer les cases à jour en premier.");
            if(data.canSave)await find(1,"");
        }catch(e){status(e.message,true);}
    })();
    return {ready,isBusy:()=>saving||loading,isDirty};
}

