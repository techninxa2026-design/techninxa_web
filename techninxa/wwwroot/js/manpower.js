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


function groupPage(){
const g=group(S.groupId),room=S.room||{messages:[],attendance:[],complaints:[],members:[]};
if(!g)return empty('Group unavailable','This group may have been archived.');
const tabs=[['chat','Chat'],['attendance','Notices'],['issues','Issues'],['people','People']];
return `<section class="mp-hero"><div class="mp-cardrow" style="align-items:flex-start">
${groupCover(g)}<div class="mp-grow"><div class="mp-eyebrow">LIVE GROUP WORKSPACE</div><h2 style="margin:8px 0">${h(g.name)}</h2>
<p>${h(g.description)} • ${room.members.length} members</p></div></div>
<div class="mp-actions" style="margin-top:19px">${badge(g.myRole.toUpperCase(),'orange')}
${S.boot.isAdmin?`<button class="mp-button secondary sm" data-action="group-edit" data-id="${g.id}">Edit</button>
<button class="mp-button secondary sm" data-action="group-assign" data-id="${g.id}">+ Assign members</button>
<button class="mp-button ghost sm" data-action="group-delete" data-id="${g.id}">Archive group</button>`:''}
${S.boot.isAdmin||g.myRole==='supervisor'?`<button class="mp-button sm" data-action="attendance-new" data-id="${g.id}">+ Publish attendance</button>`:''}
</div></section>
<div class="mp-tabs">${tabs.map(([k,n])=>`<button data-action="group-tab" data-tab="${k}" class="${S.groupTab===k?'is-active':''}">${n}
${k==='attendance'&&room.attendance.length?badge(room.attendance.length):''}</button>`).join('')}</div>
<div class="mp-pane">${S.groupTab==='chat'?groupChat(room,g):
 S.groupTab==='attendance'?groupAttendance(room,g):
 S.groupTab==='issues'?groupIssues(room,g):groupPeople(room,g)}</div>`;}
function groupChat(room,g){return `<div class="mp-card">
<div class="mp-eyebrow">GROUP CONVERSATION</div><h4>Talk with assigned workers, supervisors and engineers</h4>
<div class="mp-chat" id="mp-chat-scroll">
${room.messages.map(m=>`<div class="mp-message ${m.authorId===S.user.id?'mine':''}">
<strong>${h(m.author||u(m.authorId).name)}</strong><div>${h(m.body)}</div><small>${fmt(m.createdAt)}</small></div>`).join('')||empty('Start the conversation','Messages are visible only to group members.')}</div>
<form class="mp-chatinput" data-form="chat"><input name="text" maxlength="2000" placeholder="Message your team…" aria-label="Message" required>
<button class="mp-button" type="submit">Send ↗</button></form></div>
${room.attendance.slice(0,2).length?heading('Latest attendance notices'):''}
<div class="mp-list">${room.attendance.slice(0,2).map(attendanceCard).join('')}</div>`;}
function approvalBox(a){const approved=a.approvals||[],pending=a.pendingEngineers||[],yes=approved.length>0;
return `<div class="mp-approval ${yes?'approved':''}">
<strong>${yes?'✓ ENGINEER APPROVED':'◷ AWAITING ENGINEER APPROVAL'}</strong>
${approved.length?`<div style="margin-top:6px">${approved.map(p=>h(p.engineerName)+' • '+fmt(p.approvedAt)).join('<br>')}</div>`:''}
${pending.length?`<div style="margin-top:6px">Pending: ${pending.map(x=>h(x.name)).join(', ')}</div>`:''}
</div>`;}
function attendanceCard(a){return `<article class="mp-notice"><div class="mp-cardrow">
<div class="mp-cover">◉</div><div class="mp-grow"><div class="mp-eyebrow">OFFICIAL ATTENDANCE NOTICE</div>
<h4 style="margin:2px 0">${h(a.date)}</h4><p>${h(a.groupName)} · PTW ${h(a.permitCode||'Legacy')}</p></div>
${a.current?badge('CURRENT','orange'):badge('SUPERSEDED')}</div>
<div class="mp-grid two"><div class="mp-card" style="background:#e5f7eb"><span class="mp-stat" style="color:#138457">${a.present}</span><div class="mp-statline" style="color:#138457">PRESENT</div></div>
<div class="mp-card" style="background:#ffeaea"><span class="mp-stat" style="color:#b91c1c">${a.absent}</span><div class="mp-statline" style="color:#b91c1c">ABSENT</div></div></div>
<div class="mp-chips">${badge(hh(a.totalHours)+' hours')}${badge(hh(a.overtimeHours)+'h overtime','orange')}</div>
${approvalBox(a)}<button class="mp-button secondary sm" data-action="record-open" data-id="${a.id}">View attendance / review →</button>
</article>`;}
function groupAttendance(room,g){return `<div class="mp-actions" style="margin-bottom:12px">
${S.boot.isAdmin||g.myRole==='supervisor'?`<button class="mp-button" data-action="attendance-new" data-id="${g.id}">+ Publish official attendance</button>`:''}</div>
<div class="mp-list">${room.attendance.length?room.attendance.map(attendanceCard).join(''):
empty('No attendance notices','Supervisors publish a dated notice with a verified Work Permit.')}</div>`;}
function groupIssues(room,g){return `<div class="mp-actions" style="margin-bottom:12px">
${g.myRole==='engineer'&&!S.boot.isAdmin?`<button class="mp-button" data-action="complaint-new">+ Report issue</button>`:''}</div>
<div class="mp-list">${room.complaints.length?room.complaints.map(c=>`<div class="mp-card">
<div class="mp-cardrow"><div class="mp-cover">⚠</div><div class="mp-grow"><h4>${h(c.author||u(c.authorId).name)}</h4>
<p>${fmt(c.createdAt)}</p></div>${badge(c.status,c.status==='Resolved'?'green':c.status==='Open'?'red':'orange')}</div>
<p style="margin-top:11px;color:#152c3c">${h(c.body)}</p>
${S.boot.isAdmin||g.myRole==='supervisor'?`<div class="mp-actions">
${['Open','Under Review','Resolved'].map(status=>`<button class="mp-button sm ${c.status===status?'':'secondary'}"
 data-action="complaint-status" data-id="${c.id}" data-status="${status}">${status}</button>`).join('')}</div>`:''}</div>`).join(''):
empty('No issues','Engineers can submit a complaint for supervisors to review.')}</div>`;}
function groupPeople(room,g){return `${heading('Assigned group members',badge(room.members.length+' WORKERS'))}
<div class="mp-list">${room.members.map(m=>`<div class="mp-card mp-cardrow">${avatar(m.name)}
<div class="mp-grow"><h4>${h(m.name)}</h4><p>Assigned ${h(m.assignedOn)}</p></div>
${badge(m.role.toUpperCase(),m.role==='supervisor'?'orange':m.role==='engineer'?'blue':'')}</div>`).join('')||empty('No assignments','Admin can assign registered team members with dates and roles.')}</div>`;}
function openDialog(title,body,footer=''){const old=document.querySelector('.mp-dialog');if(old)old.close();
const d=document.createElement('dialog');d.className='mp-dialog';d.innerHTML=`<div class="mp-dialogheader">
<div><div class="mp-eyebrow">CYTECH / WORKSPACE</div><h3>${h(title)}</h3></div>
<button class="mp-pageback" data-action="dialog-close" aria-label="Close">✕</button></div>
<div class="mp-dialogbody">${body}</div>${footer?`<div class="mp-dialogfooter">${footer}</div>`:''}`;
document.body.append(d);d.showModal();d.addEventListener('close',()=>{S.scan=null;d.remove();});return d;}
function openTeamEditor(id){const t=team(id);openDialog(t?'Edit team':'Create team',`<form class="mp-form" data-form="team" data-id="${t?.id||''}">
<label class="mp-field">Team name<input name="name" required maxlength="150" value="${h(t?.name||'')}"></label>
<label class="mp-field">Description<textarea name="description" maxlength="700">${h(t?.description||'')}</textarea></label>
<div class="mp-label">Select registered workers</div><div class="mp-memberselect">
${S.boot.people.filter(x=>!x.isAdmin).map(p=>`<label class="mp-member">
<input type="checkbox" name="members" value="${p.id}" ${t?.members.includes(p.id)?'checked':''}>
${avatar(p.name)}<span><strong>${h(p.name)}</strong><br>@${h(p.username)}</span></label>`).join('')}</div>
<button class="mp-button block" type="submit">${t?'SAVE TEAM':'CREATE TEAM'}</button></form>`);}
function openGroupEditor(id){const g=group(id);openDialog(g?'Edit group':'Create group',`<form class="mp-form" data-form="group" data-id="${g?.id||''}">
<label class="mp-field">Group name<input name="name" required maxlength="150" value="${h(g?.name||'')}"></label>
<label class="mp-field">Description<textarea name="description" maxlength="700">${h(g?.description||'')}</textarea></label>
<label class="mp-field">Optional group image<input type="file" name="image" accept="image/jpeg,image/png,image/webp">
<span class="mp-formnote">If omitted, a Cytech illustration is displayed.</span></label>
<button class="mp-button block" type="submit">${g?'SAVE GROUP':'CREATE GROUP'}</button></form>`);}
function openAssignEditor(id){const g=group(id),selected=new Map(g?.members.map(m=>[m.userId,m])||[]);
const eligible=[...new Set(S.boot.teams.flatMap(t=>t.members))].map(u).filter(x=>!x.isAdmin);
openDialog('Assign members / '+g?.name,`<form class="mp-form" data-form="assign" data-id="${id}">
<p>Choose any registered worker from active teams. A member can be in multiple groups.</p>
<div class="mp-memberselect">${eligible.map(p=>{const m=selected.get(p.id);return `<label class="mp-member">
<input type="checkbox" class="mp-user-check" value="${p.id}" ${m?'checked':''}>
${avatar(p.name)}<span><strong>${h(p.name)}</strong><br>@${h(p.username)}</span>
<select class="mp-roleSelect" data-role="${p.id}" aria-label="Role of ${h(p.name)}">
${['member','supervisor','engineer'].map(role=>`<option ${m?.role===role?'selected':''}>${role}</option>`).join('')}</select>
<input class="mp-day" type="date" data-day="${p.id}" value="${m?.assignedOn||today()}" aria-label="Assignment date"></label>`;}).join('')}</div>
<button class="mp-button block" type="submit">SAVE ASSIGNMENTS</button></form>`);}
function openNoticeEditor(){const ids=[...new Set(S.boot.teams.flatMap(x=>x.members))].map(u).filter(x=>!x.isAdmin);
openDialog('Publish work notice',`<form data-form="work-notice" class="mp-form">
<div class="mp-card" style="background:var(--mp-navy);color:#fff"><div class="mp-eyebrow">NEW COMPANY ASSIGNMENT</div>
<h3>Tell workers exactly where to report.</h3></div>
<label class="mp-field">Company name<input name="company" maxlength="150" required></label>
<label class="mp-field">Work site / location<input name="location" maxlength="250" required></label>
<div class="mp-grid two"><label class="mp-field">Reporting date<input type="date" name="date" required value="${today()}"></label>
<label class="mp-field">Reporting time<input type="time" name="time" required value="08:00"></label></div>
<label class="mp-field">Instructions<textarea name="instructions" maxlength="1200"></textarea></label>
<div class="mp-label">Workers from all teams</div>
<div class="mp-memberselect">${ids.map(p=>`<label class="mp-member"><input type="checkbox" name="members" value="${p.id}">
${avatar(p.name)}<span>${h(p.name)}<br><small>@${h(p.username)}</small></span></label>`).join('')}</div>
<button class="mp-button block" type="submit">PUBLISH WORK NOTICE</button></form>`);}
function openNoticeDetails(id){const n=S.boot.notices.find(x=>x.id===Number(id));if(!n)return;
openDialog(n.company,`<div class="mp-list">
<div class="mp-card"><div class="mp-eyebrow">REPORTING DATE AND TIME</div><h4>${h(n.date)} • ${h(n.reportingTime)}</h4>
<p>Site: ${h(n.location)}</p><p>${h(n.instructions||'No extra instructions')}</p></div>
${heading('Assigned workers',badge(n.members.length+' MEMBERS'))}
${n.members.map(id=>`<div class="mp-card mp-cardrow">${avatar(u(id).name)}<div class="mp-grow"><strong>${h(u(id).name)}</strong></div>
${id===S.user.id?badge('YOU','orange'):''}</div>`).join('')}</div>`);}

})();
