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


async function loadAccount(){
const [year,month]=S.month.split('-').map(Number);
S.account=await api('admin/accounts?year='+year+'&month='+month+
 (S.accountGroup?'&groupId='+S.accountGroup:''));
}
function accountsPage(){
if(!S.boot.isAdmin)return empty('Admin only','Account information is private.');
const a=S.account||{workers:[],gross:0,regularPay:0,overtimePay:0,workedHours:0};
return `<section class="mp-hero"><div class="mp-eyebrow">PAYROLL / ADMIN</div>
<h2>Every hour.<br>Every taka.</h2><p>Monthly wages, employee hourly rates and historical attendance snapshots.</p>
<div class="mp-actions" style="margin-top:17px"><button class="mp-button" data-action="worker-edit">+ Add worker</button>
<button class="mp-button secondary" data-action="overtime-settings">Overtime policy</button></div></section>
${heading('Monthly earnings',badge('GROSS WAGES','green'))}
<div class="mp-toolbar"><label class="mp-field" style="flex:1">Month<input id="mp-account-month" type="month" value="${h(S.month)}"></label>
<label class="mp-field" style="flex:1">Group<select id="mp-account-group"><option value="">All groups</option>
${S.boot.groups.map(g=>`<option value="${g.id}" ${String(S.accountGroup)===String(g.id)?'selected':''}>${h(g.name)}</option>`).join('')}</select></label>
<button class="mp-button secondary" data-action="account-refresh">Apply</button>
<button class="mp-button" data-action="account-pdf">Download monthly PDF</button></div>
<div class="mp-grid four">
<div class="mp-card"><div class="mp-stat">${money(a.gross)}</div><div class="mp-statline">GROSS WAGES</div></div>
<div class="mp-card"><div class="mp-stat">${hh(a.workedHours)}h</div><div class="mp-statline">TOTAL HOURS</div></div>
<div class="mp-card"><div class="mp-stat">${money(a.regularPay)}</div><div class="mp-statline">REGULAR PAY</div></div>
<div class="mp-card"><div class="mp-stat">${money(a.overtimePay)}</div><div class="mp-statline">OVERTIME PAY</div></div></div>
${heading('Worker wage register')}
<div class="mp-tablewrap"><table class="mp-table"><thead><tr><th>Worker</th><th>Hourly rate</th><th>Worked</th><th>Overtime</th><th>Gross</th><th>Actions</th></tr></thead>
<tbody>${a.workers.map(w=>`<tr><td><strong>${h(w.name)}</strong><br><small>@${h(w.username)}</small></td>
<td>${w.hourlyRate==null?'Rate not set':money(w.hourlyRate)}</td><td>${hh(w.workedHours)}h</td>
<td>${hh(w.overtimeHours)}h</td><td><strong>${money(w.gross)}</strong></td>
<td><button class="mp-button secondary sm" data-action="worker-shifts" data-id="${w.id}">Statement</button>
<button class="mp-button ghost sm" data-action="worker-edit" data-id="${w.id}">Edit</button></td></tr>`).join('')}</tbody></table></div>
<div class="mp-formnote" style="margin-top:12px">Gross wages only. Overtime rates are captured at publication and later wage edits do not change prior reports.</div>`;}
function openWorkerEditor(id){const w=S.boot.people.find(x=>x.id===Number(id));openDialog(w?'Edit worker':'Register worker',`<form class="mp-form" data-form="worker" data-id="${w?.id||''}">
<label class="mp-field">Full name<input name="name" required maxlength="120" value="${h(w?.name||'')}"></label>
<label class="mp-field">Username<input name="username" required maxlength="60" value="${h(w?.username||'')}"></label>
<label class="mp-field">Hourly pay (BDT)<input name="hourlyRate" required type="number" min="0" max="1000000" step=".01" value="${w?.hourlyRate??0}"></label>
<label class="mp-field">${w?'New password (optional)':'Initial login password'}<input name="password" type="password" minlength="8" ${w?'':'required'} autocomplete="new-password"></label>
<div class="mp-formnote">Workers can sign in with the password, or register themselves and be assigned to teams.</div>
<button class="mp-button block" type="submit">${w?'UPDATE WORKER':'CREATE WORKER'}</button></form>`);}
function openWorkerShifts(id){const w=S.account?.workers.find(x=>x.id===Number(id));if(!w)return;
openDialog('Monthly statement / '+w.name,`<div class="mp-card"><h4>${h(w.name)}</h4>
<p>Regular: ${hh(w.regularHours)}h · Overtime: ${hh(w.overtimeHours)}h</p>
<h3 style="color:var(--mp-green)">${money(w.gross)}</h3></div>
<div class="mp-tablewrap"><table class="mp-table"><thead><tr><th>Date</th><th>Group</th><th>Hours</th><th>Overtime</th><th>Rate</th><th>Gross</th></tr></thead>
<tbody>${w.shifts.map(x=>`<tr><td>${h(x.date)}</td><td>${h(x.group)}</td>
<td>${hh(x.regularHours)}h</td><td>${hh(x.overtimeHours)}h</td><td>${money(x.rate)}</td><td>${money(x.gross)}</td></tr>`).join('')||'<tr><td colspan="6">No recorded shifts for this month.</td></tr>'}</tbody></table></div>`);}
function openOvertime(){openDialog('Overtime policy',`<form class="mp-form" data-form="overtime">
<div class="mp-card" style="background:#fff4e8"><h4>Applies to new attendance only</h4>
<p>Eight hours count as one regular day. Beyond 8h, hourly earnings use this saved multiplier.</p></div>
<label class="mp-field">Overtime multiplier<select name="multiplier">
${[1,1.5,2].map(x=>`<option value="${x}" ${Number(S.boot.overtimeMultiplier)===x?'selected':''}>${x.toFixed(1)}×</option>`).join('')}</select></label>
<button class="mp-button block" type="submit">SAVE OVERTIME POLICY</button></form>`);}
async function loadRecords(){S.records=await api('attendance'+
 (S.recordDate?'?date='+S.recordDate:''));}
function recordsPage(){
if(!S.boot.isAdmin)return empty('Admin only','Attendance records require administrator access.');
const groups=S.boot.groups;
const filtered=S.records.filter(a=>(!S.recordSearch||[a.groupName,a.permitCode,a.date,
 ...a.members.map(x=>x.name)].join(' ').toLowerCase().includes(S.recordSearch.toLowerCase()))&&
 (!S.recordGroup||a.groupId===Number(S.recordGroup))&&
 (S.recordStatus==='all'||(S.recordStatus==='verified'?a.hasPermit:!a.hasPermit)));
const dates=[...new Set(filtered.map(a=>a.date))].sort().reverse();
return `<section class="mp-hero"><div class="mp-eyebrow">ADMIN / ATTENDANCE RECORDS</div>
<h2>Every shift.<br>Every Work Permit.</h2><p>Review all attendance, hours, overtime, original scans and engineer decisions.</p>
<div class="mp-actions" style="margin-top:18px"><button class="mp-button" data-action="print-day">▤ Print daily attendance</button></div></section>
${heading('Search attendance',badge(filtered.length+' REPORTS'))}
<div class="mp-toolbar">
<input id="mp-record-search" placeholder="Permit code, worker or group…" value="${h(S.recordSearch)}">
<input id="mp-record-date" type="date" value="${h(S.recordDate)}">
<select id="mp-record-group"><option value="">All groups</option>${groups.map(g=>`<option value="${g.id}" ${String(S.recordGroup)===String(g.id)?'selected':''}>${h(g.name)}</option>`).join('')}</select>
<select id="mp-record-status"><option value="all" ${S.recordStatus==='all'?'selected':''}>All permits</option>
<option value="verified" ${S.recordStatus==='verified'?'selected':''}>Verified photo</option>
<option value="legacy" ${S.recordStatus==='legacy'?'selected':''}>Legacy / missing</option></select>
<button class="mp-button secondary" data-action="records-clear">Reset</button></div>
<div class="mp-list">${dates.map(date=>`<section>
${heading(date,`<button class="mp-button secondary sm" data-action="print-day" data-date="${date}">▤ Print this day</button>`)}
<div class="mp-list">${filtered.filter(x=>x.date===date).map(a=>`<div class="mp-card">
<div class="mp-cardrow"><div class="mp-cover">▤</div><div class="mp-grow"><h4>${h(a.groupName)}</h4>
<p>PTW ${h(a.permitCode||'No legacy permit')}</p></div>${badge(a.current?'CURRENT':'SUPERSEDED',a.current?'orange':'')}</div>
<div class="mp-chips" style="margin:12px 0">${badge(a.present+' Present','green')}${badge(a.absent+' Absent','red')}
${badge(hh(a.totalHours)+'h worked')}${badge(hh(a.overtimeHours)+'h OT','orange')}</div>
${approvalBox(a)}<button class="mp-button secondary sm" style="margin-top:10px" data-action="record-open" data-id="${a.id}">View full record and photo</button>
</div>`).join('')}</div></section>`).join('')||empty('No matching attendance','Choose another day, group or search value.')}</div>`;}
async function loadApprovals(){S.approvals=await api('approvals?status='+S.approvalTab);}
function approvalsPage(){const entries=S.approvals||[];return `<section class="mp-hero">
<div class="mp-eyebrow">ENGINEERING / ATTENDANCE REVIEW</div>
<h2>${S.boot.pendingApprovals>0?S.boot.pendingApprovals+' attendance notices need your approval.':'You are all caught up.'}</h2>
<p>Review member hours, overtime and Work Permit before approving.</p></section>
<div class="mp-tabs"><button data-action="approval-tab" data-tab="pending" class="${S.approvalTab==='pending'?'is-active':''}">Pending (${S.boot.pendingApprovals})</button>
<button data-action="approval-tab" data-tab="approved" class="${S.approvalTab==='approved'?'is-active':''}">Approved</button></div>
${heading(S.approvalTab==='pending'?'Awaiting your approval':'Approval history',badge(entries.length+' RECORDS'))}
<div class="mp-list">${entries.map(a=>`<div class="mp-card">
<div class="mp-cardrow"><div class="mp-cover">✓</div><div class="mp-grow"><h4>${h(a.groupName)}</h4><p>${h(a.date)} · PTW ${h(a.permitCode)}</p></div>${badge(a.current?'CURRENT':'SUPERSEDED')}</div>
<div class="mp-chips" style="margin:12px 0">${badge(a.present+' present','green')}${badge(a.absent+' absent','red')}
${badge(hh(a.totalHours)+'h worked')}${badge(hh(a.overtimeHours)+'h overtime')}</div>
${approvalBox(a)}<button class="mp-button ${a.canApprove?'':'secondary'} sm" style="margin-top:11px" data-action="record-open" data-id="${a.id}">
${a.canApprove?'Review & approve':'View approval'}</button></div>`).join('')||
empty(S.approvalTab==='pending'?'No pending approvals':'No approvals yet',
S.approvalTab==='pending'?'New attendance in your assigned engineer groups appears here.':'Your approved notices are retained here.')}</div>`;}
function openAttendanceEditor(groupId){
const g=group(groupId);S.scan=null;
openDialog('Publish attendance / '+g?.name,`<form class="mp-form" data-form="attendance" data-id="${groupId}">
<div class="mp-card" style="background:var(--mp-navy);color:#fff">
<div class="mp-eyebrow">OFFICIAL GROUP NOTICE</div><h3 style="font-size:23px;margin:9px 0">Who attended today?</h3>
<p style="color:#b9c8d5">${h(g?.name)}</p>
<label class="mp-field" style="color:#fff">Attendance date<input name="date" type="date" required value="${today()}"></label></div>
<div class="mp-card"><div class="mp-cardrow"><div class="mp-cover">▤</div><div class="mp-grow">
<h4>Work Permit</h4><p>Mandatory full-page readable scan. Printed 5-digit PTW code required.</p></div>
${badge('REQUIRED','red')}</div>
<div class="mp-grid two" style="margin-top:14px"><label class="mp-button secondary sm">📷 Scan camera
<input id="mp-permit-camera" type="file" accept="image/jpeg,image/png" capture="environment" hidden></label>
<label class="mp-button secondary sm">▧ From gallery
<input id="mp-permit-gallery" type="file" accept="image/jpeg,image/png" hidden></label></div>
<div id="mp-permit-feedback" class="mp-preview" style="margin-top:12px">Choose a well-lit full-page photo without shadows or glare.</div>
<label class="mp-member" style="margin-top:10px">
<input type="checkbox" id="mp-permit-confirm" disabled><span>I've checked that the detected code matches the original Work Permit.</span></label>
</div>
${heading('Member attendance',`<div class="mp-actions"><button type="button" class="mp-btnlink" data-action="attendance-all" data-present="yes">ALL PRESENT</button>
<button type="button" class="mp-btnlink" data-action="attendance-all" data-present="no">ALL ABSENT</button></div>`)}
<div class="mp-list" id="mp-attendance-members">
${g.members.map(m=>`<div class="mp-attendance-member" data-member="${m.userId}">
<div class="mp-cardrow">${avatar(u(m.userId).name)}
<div class="mp-grow"><strong>${h(u(m.userId).name)}</strong><p style="margin:0;font-size:10px">${h(m.role.toUpperCase())}</p></div>
<label class="mp-field" style="width:120px">Present<select class="mp-present" data-user="${m.userId}">
<option value="yes" selected>Present</option><option value="no">Absent</option></select></label></div>
<div class="mp-cardrow" style="margin-top:12px"><div class="mp-grow"><span class="mp-label">HOURS WORKED</span><p>8h = 1 day; over 8h = overtime</p></div>
<label class="mp-field" style="width:105px"><input class="mp-hours" type="number" min="0" max="24" step=".5" value="8"></label></div>
<div class="mp-shift-label mp-badge orange">1 day</div>
</div>`).join('')}</div>
<button class="mp-button block" type="submit" id="mp-attendance-submit" disabled>VERIFY WORK PERMIT FIRST</button>
</form>`);}
async function openRecord(id){
const a=await api('attendance/'+id);
const details=`<div class="mp-list">
<div class="mp-card" style="background:var(--mp-navy);color:#fff"><div class="mp-eyebrow">OFFICIAL ATTENDANCE DETAILS</div>
<h3>${h(a.groupName)}<br><small>${h(a.date)}</small></h3>
<p style="color:#dce6ef">${a.current?'Current report':'Superseded report'} · Published ${fmt(a.publishedAt)}</p></div>
<div class="mp-card"><div class="mp-eyebrow">WORK PERMIT CODE</div><h2 style="letter-spacing:3px">${h(a.permitCode||'LEGACY')}</h2>
${a.hasPermit?`<a class="mp-button secondary sm" href="/manpower/api/attendance/${a.id}/permit" target="_blank" rel="noopener">Open full-page photo</a>
<div class="mp-qrpreview" style="margin-top:10px"><img loading="lazy" alt="Scanned Work Permit ${h(a.permitCode)}" src="/manpower/api/attendance/${a.id}/permit"></div>`:badge('No legacy scan','red')}</div>
${approvalBox(a)}
${heading('Member attendance')}
${a.members.map(m=>`<div class="mp-attendance-member"><div class="mp-cardrow">${avatar(m.name)}
<div class="mp-grow"><strong>${h(m.name)}</strong></div>${badge(m.present?'PRESENT':'ABSENT',m.present?'green':'red')}</div>
<div class="mp-chips" style="margin-top:10px">${badge(hh(m.hours)+'h worked')}
${badge(hh(m.regularHours)+'h regular')}${badge(hh(m.overtimeHours)+'h OT','orange')}</div></div>`).join('')}
${a.canApprove?`<button data-action="record-approve" data-id="${a.id}" class="mp-button success block">✓ Approve this attendance</button>`:''}
</div>`;
openDialog('Attendance review',details);
}
function openDailyPrint(date){const value=date||S.recordDate||today(),groupId=S.recordGroup;
openDialog('Print daily attendance',`<form class="mp-form" data-form="daily-pdf">
<div class="mp-card" style="background:var(--mp-navy);color:#fff"><div class="mp-eyebrow">ADMIN / ATTENDANCE RECORDS</div>
<h3>One day. Complete record.</h3><p style="color:#cfdae4">Generate A4 PDF with worker hours, overtime, engineer approvals and original permits.</p></div>
<label class="mp-field">Attendance date<input name="date" type="date" required value="${h(value)}"></label>
<label class="mp-field">Group<select name="groupId"><option value="">All groups</option>
${S.boot.groups.map(g=>`<option value="${g.id}" ${String(groupId)===String(g.id)?'selected':''}>${h(g.name)}</option>`).join('')}</select></label>
<label class="mp-member"><input type="checkbox" name="photos" checked><span>Include the original Work Permit photos as attachment pages</span></label>
<button class="mp-button block" type="submit">▤ Download / print daily PDF</button>
<p class="mp-formnote">The PDF contains only current reports for each group/date. All historical revisions remain in the database.</p></form>`);}


async function loadGroup(id){S.tab='groups';S.groupId=Number(id);S.groupTab='chat';
try{
 S.room=await api('groups/'+id+'/room');
 S.room.attendance=await api('attendance?groupId='+id);
 if(S.signal?.state==='Connected')await S.signal.invoke('JoinGroup',Number(id));
}catch(e){S.groupId=null;alertMsg(e.message,true);}render();
document.querySelector('#mp-chat-scroll')?.scrollTo(0,999999);}
async function reloadGroup(){if(!S.groupId)return;const id=S.groupId;
try{S.room=await api('groups/'+id+'/room');S.room.attendance=await api('attendance?groupId='+id);}
catch(e){alertMsg(e.message,true);}render();}
function download(path){
const a=document.createElement('a');a.href='/manpower/api/'+path;a.download='';
document.body.appendChild(a);a.click();a.remove();
}
async function action(event){
const el=event.target.closest('[data-action]');if(!el||el.disabled)return;
const name=el.dataset.action,id=Number(el.dataset.id);
try{
switch(name){
case'nav':await navigate(el.dataset.tab);break;
case'auth-switch':S.register=!S.register;render();break;
case'logout':await post('auth/logout',{});window.location.assign('/manpower');return;
case'group-open':await loadGroup(id);break;
case'group-back':S.groupId=null;S.room=null;S.groupTab='chat';render();break;
case'group-tab':S.groupTab=el.dataset.tab;render();break;
case'team-edit':openTeamEditor(id||null);break;
case'group-edit':openGroupEditor(id||null);break;
case'group-assign':openAssignEditor(id);break;
case'notice-new':openNoticeEditor();break;
case'notice-detail':openNoticeDetails(id);break;
case'attendance-new':openAttendanceEditor(id);break;
case'complaint-new':openDialog('Report an engineering issue',`<form class="mp-form" data-form="complaint">
<p>Issues are highlighted for administrators and supervisors in this group.</p>
<label class="mp-field">Describe the complaint<textarea name="text" required minlength="5" maxlength="4000"></textarea></label>
<button class="mp-button block" type="submit">SUBMIT COMPLAINT</button></form>`);break;
case'complaint-status':
 await put('groups/'+S.groupId+'/complaints/'+id+'/status',{status:el.dataset.status});
 await reloadGroup();alertMsg('Complaint status updated.');break;
case'team-delete':
 if(!confirm('Archive this team? Historical notices remain.'))break;
 await del('teams/'+id);await refresh();render();alertMsg('Team archived.');break;
case'group-delete':
 if(!confirm('Archive this group? Historical payroll, attendance and scanned permits will be retained.'))break;
 await del('groups/'+id);S.groupId=null;S.room=null;await refresh();render();alertMsg('Group archived.');break;
case'attendance-all':
 document.querySelectorAll('#mp-attendance-members .mp-attendance-member').forEach(row=>{
 const present=el.dataset.present==='yes',select=row.querySelector('.mp-present'),hours=row.querySelector('.mp-hours');
 select.value=present?'yes':'no';hours.disabled=!present;hours.value=present?'8':'0';updateShift(row);
 });break;
case'record-open':await openRecord(id);break;
case'record-approve':
 if(!confirm('Confirm that you have reviewed this attendance, hours and Work Permit? Your approval name and time will be recorded.'))break;
 await post('attendance/'+id+'/approve',{});await refresh();
 if(S.groupId)await reloadGroup();
 else if(S.tab==='approvals')await loadApprovals();
 else if(S.tab==='records')await loadRecords();
 await openRecord(id);render();alertMsg('Attendance approved and recorded.');break;
case'approval-tab':S.approvalTab=el.dataset.tab;await loadApprovals();render();break;
case'account-refresh':
 S.month=document.getElementById('mp-account-month')?.value||S.month;
 S.accountGroup=document.getElementById('mp-account-group')?.value||'';
 await loadAccount();render();break;
case'account-pdf':{
 const [year,month]=S.month.split('-').map(Number);
 download('admin/reports/monthly.pdf?year='+year+'&month='+month+
 (S.accountGroup?'&groupId='+S.accountGroup:''));
 break;}
case'worker-edit':openWorkerEditor(id||null);break;
case'worker-shifts':openWorkerShifts(id);break;
case'overtime-settings':openOvertime();break;
case'print-day':openDailyPrint(el.dataset.date||'');break;
case'records-clear':
 S.recordDate='';S.recordGroup='';S.recordSearch='';S.recordStatus='all';await loadRecords();render();break;
case'dialog-close':document.querySelector('.mp-dialog')?.close();break;
default:break;
}
}catch(e){alertMsg(e.message,true);}
}
function updateShift(row){
const on=row.querySelector('.mp-present')?.value==='yes',hours=Number(row.querySelector('.mp-hours')?.value||0);
const label=row.querySelector('.mp-shift-label');
if(!label)return;
label.textContent=!on?'ABSENT · 0 HOURS':hours>=8?'1 day'+(hours>8?' + '+hh(hours-8)+'h overtime':''):
hh(hours)+'h · partial day';
}
function change(event){
const el=event.target;
if(el.matches('.mp-present')){
const row=el.closest('.mp-attendance-member');if(!row)return;
const hours=row.querySelector('.mp-hours');hours.disabled=el.value==='no';
hours.value=el.value==='no'?'0':'8';updateShift(row);
}
if(el.matches('.mp-hours'))updateShift(el.closest('.mp-attendance-member'));
if(el.id==='mp-permit-confirm'){
 const b=document.querySelector('#mp-attendance-submit');
 if(b){b.disabled=!(S.scan&&el.checked);b.textContent=b.disabled?'VERIFY WORK PERMIT FIRST':'PUBLISH OFFICIAL NOTICE';}
}
if(el.id==='mp-permit-camera'||el.id==='mp-permit-gallery')scanPermit(el.files?.[0]);
if(el.id==='mp-account-month')S.month=el.value||S.month;
if(el.id==='mp-account-group')S.accountGroup=el.value;
if(el.id==='mp-record-date'){S.recordDate=el.value;loadRecords().then(render).catch(e=>alertMsg(e.message,true));}
if(el.id==='mp-record-group'){S.recordGroup=el.value;render();}
if(el.id==='mp-record-status'){S.recordStatus=el.value;render();}
}
async function scanPermit(file){
if(!file)return;
const box=document.getElementById('mp-permit-feedback'),confirm=document.getElementById('mp-permit-confirm');
if(!box||!confirm)return;
S.scan=null;confirm.checked=false;confirm.disabled=true;
const b=document.getElementById('mp-attendance-submit');if(b){b.disabled=true;b.textContent='VERIFY WORK PERMIT FIRST';}
const url=URL.createObjectURL(file);
box.innerHTML=`<strong>Scanning the complete page and permit code…</strong>
<p class="mp-formnote">Checking OCR, location and sharpness; this may require a retake.</p>
<img src="${url}" alt="Work Permit preview" style="max-height:220px;object-fit:contain">`;
try{
 const body=new FormData();body.append('image',file);
 const scan=await api('permit/scan',{method:'POST',body,raw:true});
 S.scan=scan;confirm.disabled=false;
 box.innerHTML=`<div class="mp-verified"><div class="mp-eyebrow" style="color:#168355">DETECTED WORK PERMIT CODE</div>
 <strong>${h(scan.code)}</strong><p>Confirm the 5-digit number matches the photograph before publishing.</p></div>
 <div class="mp-qrpreview" style="margin-top:9px"><img src="${url}" alt="Work Permit photo" style="max-height:270px"></div>`;
}catch(e){box.innerHTML=`<div class="mp-approval" style="background:#ffe8e8;color:#b91c1c">
 <strong>SCAN REJECTED</strong><p>${h(e.message)}</p><p>Retake the entire page in good light, showing the printed PTW number.</p></div>`;
 alertMsg(e.message,true);}
}
async function submitted(event){
const form=event.target.closest('form[data-form]');if(!form)return;
event.preventDefault();
const type=form.dataset.form,submit=form.querySelector('button[type="submit"]');
if(submit)submit.disabled=true;
try{
switch(type){
case'auth':{
 const username=v(form.elements.username),password=form.elements.password.value,register=form.dataset.register==='yes';
 if(register&&password!==form.elements.confirm.value)throw Error('Passwords do not match.');
 await post(register?'auth/register':'auth/login',register?
 {name:v(form.elements.name),username,password}:{username,password});
 // Refresh authenticated antiforgery cookie/request token after identity changes.
 window.location.assign('/manpower');return;}
case'team':{
 const members=[...form.querySelectorAll('input[name="members"]:checked')].map(x=>Number(x.value));
 await post('teams',{id:form.dataset.id?Number(form.dataset.id):null,
 name:v(form.elements.name),description:v(form.elements.description),memberIds:members});
 closeDialog();await refresh();render();alertMsg('Team saved.');break;}
case'group':{
 const result=await post('groups',{id:form.dataset.id?Number(form.dataset.id):null,
 name:v(form.elements.name),description:v(form.elements.description)});
 const file=form.elements.image.files?.[0];
 if(file){const body=new FormData();body.append('image',file);await api('groups/'+result.id+'/cover',{method:'POST',body,raw:true});}
 closeDialog();await refresh();render();alertMsg('Group saved.');break;}
case'assign':{
 const members=[...form.querySelectorAll('.mp-user-check:checked')].map(x=>{
 const id=Number(x.value);
 return{userId:id,role:form.querySelector('[data-role="'+id+'"]').value,
 assignedOn:form.querySelector('[data-day="'+id+'"]').value};});
 await post('groups/'+form.dataset.id+'/members',{members});
 closeDialog();await refresh();if(S.groupId)await reloadGroup();else render();
 alertMsg('Group members assigned.');break;}
case'work-notice':{
 const members=[...form.querySelectorAll('input[name="members"]:checked')].map(x=>Number(x.value));
 await post('work-notices',{company:v(form.elements.company),location:v(form.elements.location),
 date:v(form.elements.date),reportingTime:v(form.elements.time),
 instructions:v(form.elements.instructions),memberIds:members});
 closeDialog();await refresh();render();alertMsg('Official work notice published.');break;}
case'chat':{
 const text=v(form.elements.text);if(!text)break;
 await post('groups/'+S.groupId+'/messages',{text});form.reset();await reloadGroup();break;}
case'complaint':
 await post('groups/'+S.groupId+'/complaints',{text:v(form.elements.text)});
 closeDialog();await reloadGroup();alertMsg('Engineering issue submitted.');break;
case'attendance':{
 const confirmed=document.getElementById('mp-permit-confirm')?.checked;
 if(!S.scan||!confirmed)throw Error('Scan the Work Permit and verify the code before publishing.');
 const members=[...form.querySelectorAll('.mp-attendance-member')].map(row=>{
 const present=row.querySelector('.mp-present').value==='yes';
 return {userId:Number(row.dataset.member),present,hours:present?Number(row.querySelector('.mp-hours').value):0};});
 const gid=Number(form.dataset.id);
 await post('groups/'+gid+'/attendance',{date:v(form.elements.date),permitToken:S.scan.token,members});
 closeDialog();await refresh();await reloadGroup();alertMsg('Official attendance published with Work Permit.');break;}
case'worker':{
 const payload={name:v(form.elements.name),username:v(form.elements.username),
 hourlyRate:Number(form.elements.hourlyRate.value),password:form.elements.password.value||null};
 if(form.dataset.id)await put('admin/workers/'+form.dataset.id,payload);
 else await post('admin/workers',payload);
 closeDialog();await refresh();await loadAccount();render();alertMsg('Worker profile saved.');break;}
case'overtime':
 await put('admin/overtime',{multiplier:Number(form.elements.multiplier.value)});
 closeDialog();await refresh();render();alertMsg('Overtime policy saved for future attendance.');break;
case'daily-pdf':{
 const date=v(form.elements.date),gid=v(form.elements.groupId),photos=form.elements.photos.checked;
 download('admin/reports/daily.pdf?date='+date+(gid?'&groupId='+gid:'')+'&includePhotos='+photos);
 closeDialog();break;}
}
}catch(e){alertMsg(e.message,true);}
finally{if(submit?.isConnected)submit.disabled=false;}
}
function closeDialog(){document.querySelector('.mp-dialog')?.close();}
async function connect(){
if(!window.signalR||S.signal)return;
try{
 const c=new window.signalR.HubConnectionBuilder().withUrl('/manpowerHub').withAutomaticReconnect().build();
 c.on('GroupUpdate',async event=>{
 if(event.groupId===S.groupId)await reloadGroup();
 if(event.kind==='approval'||event.kind==='attendance'){
 await refresh();if(S.tab==='approvals'){await loadApprovals();render();}
 else if(S.tab==='home')render();
 }});
 await c.start();S.signal=c;
 if(S.groupId)await c.invoke('JoinGroup',Number(S.groupId));
}catch(e){console.warn('Live SignalR unavailable; periodic refresh remains active.',e);}
}
document.addEventListener('click',action);
document.addEventListener('submit',submitted);
document.addEventListener('change',change);
document.addEventListener('input',event=>{
 if(event.target.id==='mp-record-search'){S.recordSearch=event.target.value;const pos=event.target.selectionStart;
 render();const input=document.getElementById('mp-record-search');input?.focus();if(input)input.setSelectionRange(pos,pos);}
 if(event.target.id==='mp-notice-search'){S.noticeSearch=event.target.value;const pos=event.target.selectionStart;
 render();const input=document.getElementById('mp-notice-search');input?.focus();if(input)input.setSelectionRange(pos,pos);}
});
setInterval(()=>{if(S.groupId&&S.user)reloadGroup().catch(()=>{});},30000);
(async()=>{try{
 const state=await api('session');if(state.signedIn){await refresh();render();await connect();}
 else{S.user=null;render();}
}catch(e){root.innerHTML='<div class="mp-empty"><strong>Unable to initialize</strong><p>'+h(e.message)+'</p></div>';}
})();

})();
