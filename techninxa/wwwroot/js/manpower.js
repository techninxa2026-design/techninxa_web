(()=> {
'use strict';
const root=document.getElementById('mp-app'),toast=document.getElementById('mp-toast');
const csrf=document.querySelector('#mp-antiforgery input[name="__RequestVerificationToken"]')?.value||'';
const S={user:null,boot:null,tab:'home',groupId:null,groupTab:'chat',room:null,
records:[],recordDate:'',recordSearch:'',recordGroup:'',recordStatus:'all',
approvals:[],approvalTab:'pending',account:null,month:new Date().toISOString().slice(0,7),
accountGroup:'',scan:null,signal:null,noticeSearch:'',register:false};
const h=x=>String(x??'').replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
const v=e=>(e?.value??'').trim();
const fmt=d=>String(d||'').replace('T',' ').slice(0,16);
const money=x=>'BDT '+Number(x||0).toLocaleString('en-BD',{minimumFractionDigits:2,maximumFractionDigits:2});
const hh=x=>Number(x||0).toLocaleString('en-BD',{maximumFractionDigits:2});
function today(){const d=new Date();return new Date(d.getTime()-d.getTimezoneOffset()*60000).toISOString().slice(0,10);}
const u=id=>S.boot?.people.find(x=>x.id===Number(id))||{id,name:'Member #'+id,username:''};
const group=id=>S.boot?.groups.find(x=>x.id===Number(id));
const team=id=>S.boot?.teams.find(x=>x.id===Number(id));
const initials=n=>String(n||'CY').split(' ').filter(Boolean).slice(0,2).map(x=>x[0]).join('').toUpperCase();
const avatar=n=>`<span class="mp-avatar" aria-hidden="true">${h(initials(n))}</span>`;
const badge=(s,c='')=>`<span class="mp-badge ${c}">${h(s)}</span>`;
const empty=(t,p)=>`<div class="mp-empty">☷<strong>${h(t)}</strong><p>${h(p)}</p></div>`;
const heading=(t,action='')=>`<div class="mp-section"><h3>${h(t)}</h3>${action}</div>`;
function alertMsg(message,bad=false){toast.textContent=String(message||'');toast.className='mp-toast show'+(bad?' bad':'');clearTimeout(alertMsg.timer);alertMsg.timer=setTimeout(()=>toast.className='mp-toast',4200);}
async function api(path,opt={}){
const method=opt.method||'GET',headers={...(opt.headers||{})};
if(method!=='GET')headers.RequestVerificationToken=csrf;
if(opt.body&&!opt.raw)headers['Content-Type']='application/json';
const res=await fetch('/manpower/api/'+path.replace(/^\//,''),{method,credentials:'same-origin',headers,body:opt.raw?opt.body:opt.body?JSON.stringify(opt.body):undefined});
const type=res.headers.get('content-type')||'';
const body=type.includes('application/json')?await res.json():await res.text();
if(!res.ok){if(res.status===401){S.user=null;S.boot=null;render();}
 throw Error(body?.error||body?.title||('Request failed ('+res.status+')'));}
return body;
}
const post=(p,b)=>api(p,{method:'POST',body:b});
const put=(p,b)=>api(p,{method:'PUT',body:b});
const del=p=>api(p,{method:'DELETE'});
async function refresh(){S.boot=await api('bootstrap');S.user=S.boot.user;}
function items(){const a=[['home','Home','⌂'],['groups','Groups','▣'],['notices','Notices','◉'],['teams','Teams','♧']];
if(S.boot?.isAdmin)a.push(['accounts','Accounts','৳'],['records','Records','▤']);
else{a.push(['profile','Profile','◯']);if(S.boot?.hasEngineerRole)a.push(['approvals','Approvals','✓']);}
return a;}
function navButton([key,name,icon]){
const count=key==='approvals'?Number(S.boot?.pendingApprovals||0):0;
return `<button data-action="nav" data-tab="${h(key)}" class="${S.tab===key?'is-active':''}"
aria-current="${S.tab===key?'page':'false'}"><strong class="mp-icon">${icon}</strong>${h(name)}
${count?'<span>'+count+'</span>':''}</button>`;
}
function brand(){return `<a class="mp-brand" href="/manpower"><span class="mp-brandmark">C</span><span class="mp-brandtext">CYTECH<small>ENGINEERING</small></span></a>`;}
function authPage(){return `<div class="mp-auth"><section class="mp-authHero">${brand()}
<div><div class="mp-eyebrow">CYTECH / MANPOWER OPERATIONS</div><h1>YOUR PEOPLE.<br>ONE POWERFUL WORKSPACE.</h1>
<p>Real workforce teams, verified work permits, attendance approvals and payroll.</p></div>
<p class="mp-authFoot">Independent accounts • Secure SQL Server workspace</p></section>
<section class="mp-authForm"><div class="mp-card"><div class="mp-eyebrow">${S.register?'JOIN THE WORKFORCE':'WELCOME BACK'}</div>
<h2>${S.register?'Create account.':'Sign in to Cytech.'}</h2>
<p>${S.register?'Register as a worker; an admin will assign your group role.':'Your assigned teams and site activity in one place.'}</p>
<form class="mp-form" data-form="auth" data-register="${S.register?'yes':'no'}">
${S.register?`<label class="mp-field">Full name<input name="name" required minlength="2" maxlength="120" autocomplete="name"></label>`:''}
<label class="mp-field">Username<input name="username" required minlength="3" maxlength="60" autocomplete="username"></label>
<label class="mp-field">Password<input name="password" type="password" minlength="8" required autocomplete="${S.register?'new-password':'current-password'}"></label>
${S.register?`<label class="mp-field">Confirm password<input name="confirm" type="password" minlength="8" required autocomplete="new-password"></label>`:''}
<button class="mp-button block" type="submit">${S.register?'CREATE ACCOUNT':'SIGN IN'} →</button></form>
<div style="text-align:center;margin-top:16px;color:#728594;font-size:12px">${S.register?'Already registered?':'New member?'}
<button data-action="auth-switch" class="mp-btnlink">${S.register?'Sign in':'Register'}</button></div></div></section></div>`;}
function shell(page){const nav=items(),greet=String(S.user.name||'').split(' ')[0];
return `<div class="mp-shell"><aside class="mp-sidebar">${brand()}
<div class="mp-kicker">WORKSPACE NAVIGATION</div><nav class="mp-nav">${nav.map(navButton).join('')}</nav>
<div class="mp-navfoot"><div class="mp-userchip">${avatar(S.user.name)}<div style="min-width:0">
<div class="mp-name">${h(S.user.name)}</div><small>${S.boot.isAdmin?'Administrator':S.boot.hasEngineerRole?'Engineering / Workforce':'Workforce member'}</small></div></div>
<button class="mp-button secondary block" data-action="logout">Sign out</button></div></aside>
<main class="mp-main"><header class="mp-topbar"><div><div class="mp-eyebrow">CYTECH / WORKFORCE</div>
<h1>${h(S.groupId&&S.tab==='groups'?group(S.groupId)?.name||'Workspace':S.tab==='home'?'Hello, '+greet:nav.find(x=>x[0]===S.tab)?.[1]||'Workspace')}</h1></div>
<div class="mp-topactions">${S.groupId&&S.tab==='groups'?`<button class="mp-button secondary sm" data-action="group-back">← Groups</button>`:badge(S.boot.isAdmin?'ADMIN':'STAFF','orange')}
${avatar(S.user.name)}</div></header><div class="mp-content">${page}</div></main>
<nav class="mp-bottomnav">${nav.map(navButton).join('')}</nav></div>`;}
function groupCover(g){return g?.hasImage?`<img class="mp-cover" alt="" src="/manpower/api/groups/${g.id}/photo">`:
'<div class="mp-cover" aria-hidden="true">♧</div>';}
function render(){
if(!S.boot||!S.user){root.innerHTML=authPage();return;}
let page='';
if(S.tab==='groups'&&S.groupId)page=groupPage();
else if(S.tab==='home')page=homePage();
else if(S.tab==='groups')page=groupsPage();
else if(S.tab==='teams')page=teamsPage();
else if(S.tab==='notices')page=noticesPage();
else if(S.tab==='accounts')page=accountsPage();
else if(S.tab==='records')page=recordsPage();
else if(S.tab==='approvals')page=approvalsPage();
else page=profilePage();
root.innerHTML=shell(page);
}
async function navigate(tab){S.tab=tab;S.groupId=null;S.room=null;
try{if(tab==='accounts')await loadAccount();if(tab==='records')await loadRecords();
 if(tab==='approvals')await loadApprovals();
 if(['home','groups','teams','notices'].includes(tab))await refresh();
}catch(e){alertMsg(e.message,true);}render();window.scrollTo(0,0);}
function homePage(){
const ts=S.boot.teams.length,gs=S.boot.groups.length;
return `<section class="mp-hero"><div class="mp-eyebrow">HELLO, ${h(S.user.name.split(' ')[0].toUpperCase())}</div>
<h2>People in sync.<br>Work in motion.</h2><p>Your assigned teams, conversations and site activities in one place.</p></section>
<div class="mp-grid" style="margin-top:-8px;position:relative">
<div class="mp-card"><div class="mp-metricIcon">♧</div><div class="mp-stat">${ts}</div><div class="mp-statline">MY TEAMS</div></div>
<div class="mp-card"><div class="mp-metricIcon">▣</div><div class="mp-stat">${gs}</div><div class="mp-statline">GROUPS</div></div>
<div class="mp-card"><div class="mp-metricIcon">◈</div><div class="mp-stat">${S.boot.notices.length}</div><div class="mp-statline">WORK NOTICES</div></div></div>
${S.boot.hasEngineerRole&&S.boot.pendingApprovals>0?`<button class="mp-card mp-warning clickable" style="width:100%;margin-top:20px;text-align:left" data-action="nav" data-tab="approvals">
<span class="mp-warningmark">⚠</span><div style="flex:1"><div class="mp-eyebrow">ACTION REQUIRED</div>
<h4>${S.boot.pendingApprovals} attendance approvals pending</h4><p>Review your assigned groups now</p></div><b>›</b></button>`:''}
${heading('Quick operations')}<div class="mp-grid two">
<button class="mp-card clickable" data-action="nav" data-tab="groups" style="text-align:left"><div class="mp-metricIcon">▣</div><h4>Group workspace</h4><p>Chat, notices and site coordination</p></button>
<button class="mp-card clickable" data-action="nav" data-tab="teams" style="text-align:left"><div class="mp-metricIcon">♧</div><h4>Manage teams</h4><p>People and group assignments</p></button></div>
${heading('Active workspaces')}<div class="mp-grid">${S.boot.groups.slice(0,6).map(groupCard).join('')||empty('No groups assigned','Ask an administrator to assign your account.')}</div>`;}
function groupCard(g){return `<button class="mp-card clickable" style="text-align:left" data-action="group-open" data-id="${g.id}">
<div class="mp-cardrow">${groupCover(g)}<div class="mp-grow"><h4>${h(g.name)}</h4><p>${h(g.description)}</p></div></div>
<div class="mp-chips" style="margin-top:15px">${badge(g.members.length+' members')}${badge(g.myRole||'Assigned','orange')}</div></button>`;}
function groupsPage(){return `<section class="mp-hero"><div class="mp-eyebrow">GROUP WORKSPACES</div><h2>Sites, people<br>and conversations.</h2>
<p>Teams, Work Permits and every attendance notice belong to a group.</p>
${S.boot.isAdmin?`<div class="mp-actions" style="margin-top:18px"><button class="mp-button" data-action="group-edit">+ Create group</button></div>`:''}</section>
${heading('Available groups',badge(S.boot.groups.length+' GROUPS'))}<div class="mp-grid">
${S.boot.groups.map(groupCard).join('')||empty('No groups yet','Create a group and assign team members.')}</div>`;}
function teamsPage(){return `<section class="mp-hero"><div class="mp-eyebrow">TEAM MANAGEMENT</div><h2>People first.<br>Always organized.</h2>
<p>Teams can include multiple registered users, with members belonging to several teams.</p>
${S.boot.isAdmin?`<div class="mp-actions" style="margin-top:18px"><button class="mp-button" data-action="team-edit">+ Create team</button></div>`:''}</section>
${heading('Teams',badge(S.boot.teams.length+' TEAMS'))}<div class="mp-grid">
${S.boot.teams.map(t=>`<div class="mp-card"><div class="mp-cardrow"><div class="mp-cover">♧</div>
<div class="mp-grow"><h4>${h(t.name)}</h4><p>${h(t.description)}</p></div></div>
<div class="mp-chips" style="margin:13px 0">${badge(t.members.length+' members','orange')}</div>
<div class="mp-actions">${t.members.slice(0,5).map(id=>avatar(u(id).name)).join('')}</div>
${S.boot.isAdmin?`<div class="mp-actions" style="margin-top:17px">
<button class="mp-button secondary sm" data-action="team-edit" data-id="${t.id}">Edit</button>
<button class="mp-button ghost sm" data-action="team-delete" data-id="${t.id}">Archive</button></div>`:''}</div>`).join('')||empty('No teams','Create a team first.')}</div>`;}
function noticesPage(){const ns=S.boot.notices.filter(x=>!S.noticeSearch||[x.company,x.location,x.date,...x.members.map(id=>u(id).name)].join(' ').toLowerCase().includes(S.noticeSearch.toLowerCase()));
return `<section class="mp-hero"><div class="mp-eyebrow">PUBLIC WORK NOTICE</div><h2>Know where.<br>Know when.</h2>
<p>Company work assignments are visible only to selected workers and their publisher.</p>
${S.boot.canPublishWorkNotice?`<div class="mp-actions" style="margin-top:18px"><button class="mp-button" data-action="notice-new">+ Publish work notice</button></div>`:''}</section>
${heading('Published notices',badge(ns.length+' NOTICES'))}
<div class="mp-toolbar"><input id="mp-notice-search" placeholder="Search company, date or worker" value="${h(S.noticeSearch)}"></div>
<div class="mp-list">${ns.map(n=>`<div class="mp-card"><div class="mp-cardrow"><div class="mp-cover">⌁</div>
<div class="mp-grow"><div class="mp-eyebrow">COMPANY WORK ASSIGNMENT</div><h4>${h(n.company)}</h4><p>${h(n.location)}</p></div>${badge(n.date,'orange')}</div>
<div class="mp-chips" style="margin:13px 0">${badge(n.reportingTime)}${badge(n.members.length+' assigned workers','blue')}</div>
<p>${h(n.instructions||'No additional instructions')}</p>
<button class="mp-button secondary sm" data-action="notice-detail" data-id="${n.id}">View details</button></div>`).join('')||empty('No work notices','Published work assignments appear here.')}</div>`;}
function profilePage(){return `<div class="mp-card" style="max-width:550px;margin:auto"><div class="mp-cardrow">
<div class="mp-avatar-xl">${h(initials(S.user.name))}</div><div><div class="mp-eyebrow">CYTECH MEMBER PROFILE</div>
<h2 style="margin:0">${h(S.user.name)}</h2><p>@${h(S.user.username)}</p></div></div>
<hr class="mp-line"><div class="mp-chips">${badge(S.boot.isAdmin?'Administrator':'Worker','orange')}${S.boot.hasEngineerRole?badge('Engineer','green'):''}</div>
<p>Teams: ${S.boot.teams.length} • Groups: ${S.boot.groups.length}</p>
<button class="mp-button danger" data-action="logout">Sign out</button></div>`;}

})();
