'use strict';
const $=s=>document.querySelector(s), main=$('main'), modal=$('#modal');
const paths={
  home:'M3 11 12 3l9 8v10H3z M9 21v-7h6v7', rules:'M3 6h5m4 0h9M3 18h10m4 0h4M8 3v6h4V3zM13 15v6h4v-6z',
  records:'M5 4h14v17H5z M9 3h6v3H9z M9 11h6M9 15h5',diagnostics:'M2 12h5l3-8 4 16 3-8h5',
  demo:'M8 4h8m-6 0v7L4 20h16l-6-9V4M7 15h10', options:'M12 2l2 3 4-1 2 4-2 3 3 3-2 4-4-1-2 4H9l-1-4-4 1-2-4 3-3-2-3 2-4 4 1z M15 12a3 3 0 1 1-6 0 3 3 0 1 1 6 0',
  clock:'M21 12a9 9 0 1 1-18 0 9 9 0 1 1 18 0 M12 7v5l3 2',
  arrow:'M4 12h16m-6-6 6 6-6 6',open:'M14 4h6v6m0-6-9 9M10 5H4v15h15v-6',
  book:'M12 6Q7 2 2 4v15q5-2 10 1 5-3 10-1V4q-5-2-10 2v14',ok:'M21 12a9 9 0 1 1-18 0 9 9 0 1 1 18 0 M8 12l3 3 5-6',
  send:'M2 11 21 3l-8 18-3-7-8-3m8 3L21 3',pause:'M8 5v14M16 5v14', play:'M7 4v16l13-8z',
  close:'m6 6 12 12M6 18 18 6',refresh:'M20 12a8 8 0 1 1-2-5l2 2m0-6v6h-6',download:'M12 3v12m-4-4 4 4 4-4M4 16v4h16v-4'
};
const icon=n=>`<svg class="icon" viewBox="0 0 24 24" aria-hidden="true"><path d="${paths[n]}"/></svg>`;
const esc=v=>String(v??'').replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
const btn=(a,t,css='outline',ic='',more='')=>`<button data-act="${a}" class="${css}" ${more}>${ic?icon(ic):''}${t}</button>`;
const tabs={home:'监控首页',rules:'报名条件',records:'讲座记录',diagnostics:'运行诊断'};
const pad=n=>(''+n).padStart(2,'0'), fmt=m=>pad(Math.floor(m/60))+':'+pad(m%60);
const iso=t=>new Date(t+28800000).toISOString(),time=t=>t?iso(t).slice(11,23):'—';
const moment=t=>t?iso(t).slice(5,16).replace('T',' '):'时间待核实';
const duration=t=>{const sec=Math.max(0,Math.floor(t/1000));return [Math.floor(sec/3600),Math.floor(sec/60)%60,sec%60].map(pad).join(':')};
const secs=t=>t>0?(t/1000).toFixed(2)+' 秒':'—';
const pair=(a,b)=>`<div class="pair"><span>${a}</span><b>${b}</b></div>`;
const pill=(s,c='')=>`<span class="pill ${c}">${s}</span>`;
const send=(action,fields={})=>chrome.webview.postMessage({action,...fields});
let S,logs=[],records=[],page='home',draft=null,filter='all',filterLogs='all',toastTimer,drag,pending,paint='',prevDemo=false;
const days=Array.from('一二三四五六日');
$('#navigation').innerHTML=Object.entries(tabs).map(([k,v])=>`<button data-tab="${k}">${icon(k)}${v}</button>`).join('');
$('#schoolBtn').innerHTML=icon('open')+' 学校窗口';
$('#sidePrefs').innerHTML=icon('options')+' 本机设置';
const info={idle:'未连接学校',auth:'需要本人登录',loading:'正在检查连接',limited:'学校要求降速',running:'自动报名中',pause:'已暂停报名',review:'已连接 · 只读检查',account:'检测到账号变化',fault:'暂时无法报名',demo:'离线演练中',demoDone:'演练已结束'};
function toast(t){$('#toast').textContent=t;$('#toast').classList.add('show');clearTimeout(toastTimer);toastTimer=setTimeout(()=>$('#toast').classList.remove('show'),3800)}
function box(title,html){
  modal.innerHTML=`<div class="head"><h2>${title}</h2>${btn('close','','text','close','aria-label="关闭"')}</div>`+html;
  if(!modal.open)modal.showModal();
}
function confirmAction(label,body,ok,job){
  pending=job;box(label,`<p>${body}</p><div class="actions" style="margin-top:20px">${btn('accept',ok,'primary')}${btn('close','返回')}</div>`);
}
function summary(r){
  const ranges=new Map();
  for(const x of r.slots){
    let key=fmt(x.start)+'–'+fmt(x.end);
    ranges.set(key,[...ranges.get(key)||[],days[x.day]]);
  }
  return (r.campuses.join('、')||'请选择地点')+' · '+(r.lead==='tomorrow'?'明天及以后':'至少提前 60 分钟')+' · '+
    (ranges.size?(r.mode==='block'?'不报 ':'只报 ')+[...ranges].map(([t,d])=>(d.length===7?'每天':d.join('')==='一二三四五'?'工作日':'周'+d.join('、'))+' '+t).join('，'):'全天可报');
}
function radar(){
  return `<svg class="radar" viewBox="0 0 320 310" aria-hidden="true">
  <defs><linearGradient id="cone" x1="0" x2="1" y1="1" y2="0"><stop offset="0" stop-color="#42ac79" stop-opacity=".05"/><stop offset="1" stop-color="#319e70" stop-opacity=".28"/></linearGradient></defs>
  <g transform="translate(157 162)" fill="none" stroke="currentColor" stroke-width="1">
  ${[31,61,92,124,157].map((r,i)=>`<circle r="${r}" stroke-opacity="${0.26-i*.036}"/>`).join('')}
  <circle r="109" stroke-dasharray="1 7" opacity=".5"/><path d="M-158 0H158M0-155V162" opacity=".13"/>
  <path d="M0 0L-18-123A124 124 0 0 1 101-72Z" fill="url(#cone)" stroke="none"/>
  <path d="M0 0L101-72" stroke-width="1.7" opacity=".75"/>
  ${[[48,-36,4],[-76,53,4],[-45,-38,3],[103,67,3]].map(([x,y,r])=>`<circle cx="${x}" cy="${y}" r="${r}" fill="#429575" stroke="white"/>`).join('')}
  <circle r="15" fill="#bde8d3" stroke="#81ccad"/><circle r="7" fill="#0c7153" stroke-width="2" stroke="white"/>
  <g transform="translate(72 -51) rotate(-9)"><rect x="-22" y="-22" width="44" height="44" fill="#fff" stroke="#b1d6c3" rx="12"/>
  <path stroke-width="2" stroke-linecap="round" stroke-linejoin="round" d="M0-6Q-5-10-11-8V7Q-5 5 0 9 5 5 11 7V-8Q5-10 0-6V9"/></g></g></svg>`;
}
function chart(data){
  const xs=data.slice(-70);if(xs.length<2)return '<div class="empty">等待读取两次新名单</div>';
  const max=Math.max(...xs,1500);
  let points=xs.map((x,i)=>[i*400/(xs.length-1),47-x*43/max].join(',')).join(' ');
  return `<svg class="signal" viewBox="0 0 400 50" preserveAspectRatio="none"><path d="M0 48H400" stroke="#dfeae2"/>
    <polygon points="0,49 ${points} 400,49" fill="#dcf4e6"/><polyline vector-effect="non-scaling-stroke" points="${points}" stroke-width="2" stroke="#19835b" fill="none"/></svg>`;
}
function entries(rows,withDate=false){
 if(!rows.length)return '<div class="empty">这里会记录每一次重要变化</div>';
 return rows.map(x=>`<div class="activity"><time>${withDate?iso(x.at).slice(5,10)+'<br>':''}${time(x.at)}</time><i class="${x.kind}"></i>
 <div>${x.title?'<strong>'+esc(x.title)+'</strong>':''}${esc(x.message)}</div></div>`).join('');
}
function home(){
 const idle=S.state==='idle',warn=['fault','limited','auth','account'].includes(S.state),live=S.active;
 const h=idle?'连接学校，开始监控':S.state==='demoDone'?'离线演练结束':info[S.state];
 const subtitle=idle?'在独立窗口登录学校 WebVPN，确认报名范围后即可开启。':
   S.demo?(S.state==='demoDone'?logs[0]?.message:'模拟放号、满员退位、断线恢复和迟到回执 · '+S.status):
   S.state==='limited'?'下次允许查询时间 '+moment(S.nextRetry):
   S.state==='review'?'请核对条件。开启前只读取名单，不会发起报名。':
   S.state==='running'?'最近读到 '+S.count+' 场讲座。仅在本人名单核实后计入报名成功。':S.status;
 let actions=S.demo?btn('exitDemo','结束演练','primary')+btn('demo','重新演练','outline','refresh'):
   S.state==='account'?btn('switch','确认切换账号','primary')+btn('window','查看学校'):
   (live?btn('pause','暂停报名','primary','pause'):
    idle||S.state==='auth'?btn('window',idle?'连接学校':'去学校登录','primary','open'):
    !S.approved?btn('rules','确认报名条件','primary','rules'):btn('start','开启自动报名','primary','play',S.canRead?'':'disabled'))+
   (idle?btn('demo','先体验演练','outline','demo'):btn('check','检查连接','outline','refresh'))+
   (live&&warn?btn('window','学校窗口'):'');
 if(!S.demo&&S.state==='auth'&&live)actions=btn('window','去学校登录','primary','open')+btn('check','检查连接','outline','refresh')+btn('pause','暂停报名','outline','pause');
 if(!S.demo&&['auth','fault'].includes(S.state))actions+=btn('reenter','重开讲座页','text');
 const metrics=[['今日查询',S.today.checks,'diagnostics'],['新发现',S.today.found,'book'],['发起报名',S.today.tried,'send'],['已确认',S.today.confirmed,'ok']];
 const steps=[['登录学校','在学校官方窗口完成验证，核对本人名单。'],['设置报名条件','选择校区、可用时间和提前量。'],['开启自动报名','关掉窗口收进托盘，电脑保持开机联网。']];
 const activity=idle?`<div class="head"><h2>首次使用</h2>${pill('只需三步','gray')}</div><div>${steps.map(([a,b],i)=>`<div class="step"><div class="number">0${i+1}</div><div><b>${a}</b><small>${b}</small></div></div>`).join('')}</div>`:
 `<div class="head"><h2>最近动态</h2>${btn('diagnostics','全部日志','text','arrow')}</div>${entries(logs.slice(0,6))}`;
 const monitor=idle?`<h2>本机设置</h2><div class="hint">登录信息留在本机的独立学校窗口。</div><div class="line"></div>
 ${pair('登录 Windows 时启动',S.startup?'已开启':'未开启')}${pair('自动恢复登录',S.autoLogin?'已开启':'未开启')}${pair('飞书通知',S.bot?'已配置':'选配')}
 <div class="line"></div>${btn('options','调整本机设置','text','options')}`:
 `<div class="head"><h2>运行状态</h2>${pill(S.demo?'模拟数据':S.canRead?'名单已核对':'待核对',S.canRead?'':'amber')}</div>
 ${pair('最近查询成功',time(S.lastList))}${pair('本人名单更新',time(S.lastPersonal))}${pair('实际查询间隔',secs(S.interval))}
 ${pair('连续正常运行',S.healthySince?duration(S.now-S.healthySince):'—')}
 ${chart(S.intervals)}<div class="line"></div><div class="row"><h3>报名条件</h3><div class="spacer"></div>${btn('rules','查看','text')}</div><p class="hint">${esc(summary(S.rules))}</p>`;
 const interrupted=live&&S.state!=='running'?'暂停提交'+(S.disconnected?' · 已中断 '+duration(Math.max(0,S.now-S.disconnected)):''):'';
 return `<div class="hero ${warn?'warn':''} ${S.state}">${radar()}<div class="eyebrow"><i class="dot"></i>${S.demo?'离线演练 · 模拟数据':idle?'西南财经大学 · 研究生系统':interrupted||(live?'监控已开启':'自动报名未开启')}</div>
 <h2>${h}</h2><p>${esc(subtitle)}</p><div class="actions">${actions}</div></div>
 <div class="metrics">${metrics.map(([name,n,i])=>`<div class="metric"><span>${icon(i)}${name}</span><strong>${Number(n).toLocaleString('zh-CN')}</strong></div>`).join('')}</div>
 <div class="split"><div class="panel">${activity}</div><div class="panel">${monitor}</div></div>`;
}


function rulesPage(){
 const r=draft, c=r.campuses;
 const pick=(group,val,label,on)=>btn('pick',label,'seg'+(on?' selected':''),'',`data-group="${group}" data-val="${val}" aria-pressed="${on}"`);
 const place=['光华','柳林','线上'].map(x=>pick('campus',x,x,c.includes(x))).join('');
 let grid='';
 for(let i=0;i<48;i++){
   grid+='<span>'+(i%2?'':fmt(i*30))+'</span>';
   for(let j=0;j<7;j++)grid+=`<button class="cell" data-index="${i*7+j}" aria-label="周${days[j]} ${fmt(i*30)}"></button>`;
 }
 return `<div class="panel"><div class="field"><strong>地点与形式</strong>${place}</div>
 <div class="field"><strong>提前量</strong>${pick('lead','hour','至少提前 60 分钟',r.lead==='hour')}${pick('lead','tomorrow','只报明天及以后',r.lead==='tomorrow')}</div>
 <div class="field"><strong>时段模式</strong>${pick('mode','block','这些时间不报',r.mode==='block')}${pick('mode','allow','只报选中时间',r.mode==='allow')}
 <div class="spacer"></div>${btn('empty','清空时段','text')}</div>
 <div class="week ${r.mode}"><div class="wh"><span>北京时间</span>${days.map(x=>'<b>周'+x+'</b>').join('')}</div><div class="matrix">${grid}</div></div>
 <p class="hint">拖动选择，每格 30 分钟。再拖一次即可擦除。只要讲座与不报时段有重叠，就会跳过。</p>
 <div class="range"><select id="weekDay" aria-label="星期"><option value="work">工作日</option><option value="all">每天</option>${days.map((d,i)=>`<option value="${i}">周${d}</option>`).join('')}</select>
 <input type="time" id="from" value="09:00" aria-label="起始时间"> 到 <input type="time" id="to" value="12:00" aria-label="结束时间">
 ${btn('add','加入时段','outline sm')}${btn('erase','移除时段','text')}</div></div>
 <div class="panel" style="margin-top:15px"><p id="summary"></p><div class="hint">符合条件的讲座均可尝试，允许时间相互重叠。校区或形式未标明时也会尝试。</div>
 <div class="actions" style="margin-top:12px">${btn('apply','应用条件','primary','',S.demo?'disabled':'')}${btn('preview','预览匹配')}${btn('reset','撤销改动','text')}</div></div>`;
}
function ranges(slots,day0,day1,start,end,fill){
 const next=[];
 for(let day=0;day<7;day++){
   const m=new Uint8Array(1441);
   slots.filter(x=>x.day===day).forEach(x=>m.fill(1,x.start,x.end));
   if(day>=day0&&day<=day1)m.fill(fill?1:0,start,end);
   let a=-1;
   for(let t=0;t<=1440;t++){
     if(m[t] && a<0)a=t;
     if(!m[t] && a>=0){next.push({day,start:a,end:t});a=-1;}
   }
 }
 return next;
}
function highlight(){
 const cells=document.querySelectorAll('.cell');
 cells.forEach((c,k)=>{
   const start=Math.floor(k/7)*30,on=draft.slots.some(x=>x.day===k%7&&x.start<start+30&&x.end>start);
   c.classList.toggle('filled',on);c.setAttribute('aria-pressed',String(on));
 });
 $('#summary').textContent=summary(draft);
}
function move(k){
 const a=drag.from;
 draft.slots=ranges(drag.saved,Math.min(a%7,k%7),Math.max(a%7,k%7),Math.floor(Math.min(a,k)/7)*30,Math.floor(Math.max(a,k)/7)*30+30,drag.fill);
 highlight();
}
main.addEventListener('pointerdown',e=>{
 const b=e.target.closest('.cell');if(!b||e.button!==0)return;
 e.preventDefault();drag={from:+b.dataset.index,saved:draft.slots,fill:!b.classList.contains('filled')};move(drag.from);
});
main.addEventListener('pointerover',e=>{if(drag&&e.buttons===1&&e.target.matches('.cell'))move(+e.target.dataset.index)});
for(const ev of ['pointerup','pointercancel','blur'])window.addEventListener(ev,()=>drag=null);
function rangeInput(add){
 const n=s=>s?Number(s.slice(0,2))*60+Number(s.slice(3)):NaN;
 let start=n($('#from').value),end=n($('#to').value),day=$('#weekDay').value;
 if(end===0)end=1440;
 if(!(end>start))return toast('结束时间须晚于开始时间，跨天请分两段');
 draft.slots=ranges(draft.slots,day==='all'||day==='work'?0:+day,day==='all'?6:day==='work'?4:+day,start,end,add);highlight();
}
const names={registered:'已报名',attended:'已参加',full:'等待余位',rejected:'学校拒绝',skipped:'未匹配',eligible:'符合条件',unknown:'结果未知',sending:'正在提交',pending:'等待核验',excluded:'已排除',removed:'已移出名单',gone:'已下架',unsent:'未发出',new:'新发现'};
const badges=k=>['registered','attended'].includes(k)?'':['pending','unknown','full','rejected','unsent'].includes(k)?'amber':'gray';
function tabsBar(groups,active,what){
 return `<div class="tabs">${Object.entries(groups).map(([k,v])=>btn(what,v,k===active?'selected':'','','data-key="'+k+'"')).join('')}</div>`;
}
function recordsPage(){
 const groups={all:'全部',registered:'已报名',attended:'已参加',waiting:'待核验',other:'未报上',excluded:'已排除'};
 const classify=k=>['pending','unknown','sending'].includes(k)?'waiting':['registered','attended','excluded'].includes(k)?k:k==='removed'?'excluded':'other';
 const selected=records.filter(x=>filter==='all'||classify(x.state)===filter);
 return `<div class="panel"><div class="head">${tabsBar(groups,filter,'filter')}${pill(selected.length+' 场','gray')}</div>
 ${selected.map(x=>`<div class="listrow"><div class="spacer"><h3>${esc(x.row.title)}</h3><small>${moment(x.row.start)} – ${x.row.end?iso(x.row.end).slice(11,16):'待核实'} &nbsp; · &nbsp; ${esc(x.row.venue||x.row.campus||'地点待确认')}</small><p>${esc(x.reason)}</p></div>
 ${pill(names[x.state]||x.state,badges(x.state))}${btn('detail','详情','text','','data-id="'+esc(x.row.id)+'"')}</div>`).join('')||'<div class="empty">这里暂时没有讲座记录</div>'}
 </div><p class="hint">已参加根据学校签到标记显示。程序不会替你退选、签到或提交心得。</p>`;
}
function diagnostics(){
 const list=logs.filter(x=>filterLogs==='all'||(filterLogs==='connection'?['health','fault','recovery'].includes(x.kind):filterLogs==='booking'?['sent','booking','found','verified'].includes(x.kind):x.kind===filterLogs));
 return `<div class="panel"><div class="head"><h2>最近的查询间隔</h2>${pill(info[S.state],S.canRead?'':'amber')}</div>
 ${chart(S.intervals)}
 <div class="field" style="margin-bottom:0;justify-content:space-between"><span>当前间隔 <b>${secs(S.interval)}</b></span><span>间隔 P95 <b>${secs(S.queryP95)}</b></span><span>发现到发出 P95 <b>${S.decisionP95<0?'—':S.decisionP95+' ms'}</b></span></div>
 <p class="hint">按最近 180 次样本统计，P95 表示有 95% 的样本不超过这个值。当前状态 · ${esc(S.status)}</p></div>
 <div class="panel" style="margin-top:16px"><div class="head"><h2>运行日志</h2>${btn('export','导出脱敏诊断','outline sm','download')}</div>
 ${tabsBar({all:'全部',booking:'报名',connection:'连接',notice:'飞书',settings:'设置'},filterLogs,'logFilter')}
 <div style="margin-top:15px">${entries(list,true)}</div></div>`;
}
function settings(){
 box('本机设置',`<h3>后台运行</h3>
 <label><input id="autostart" type="checkbox" ${S.startup?'checked':''}>登录 Windows 后启动，恢复上次状态</label>
 <label><input id="autologin" type="checkbox" ${S.autoLogin?'checked':''}>允许内置浏览器提示保存密码并自动恢复登录</label>
 <label><input id="singleConsent" type="checkbox" ${S.singleConsent?'checked':''} ${S.bound?'':'disabled'}>允许在「单处登录提示」中踢出旧电脑会话并继续登录</label>
 <p class="hint">仅对当前学校账号有效。启用后，其他电脑或网页的学校登录可能失效。未启用时会提醒你确认。</p>
 <p class="hint">自动报名期间，遇到错误入口会刷新并返回讲座页。只在 WebVPN 和研究生系统各自的统一认证页点击已自动填好的登录表单。需要扫码或验证码时会提醒你。</p>
 <div class="actions" style="margin-top:10px">${btn('savePrefs','保存运行设置','primary sm')}${btn('forget','清除学校登录数据','text danger')}</div>
 <div class="line"></div><div class="head"><h3>飞书群机器人</h3>${pill(S.bot?'已配置':'选配','gray')}</div>
 <p class="hint">需本人登录立即提醒，其他故障持续 30 秒提醒。5、15 分钟仍未恢复会再提醒，之后每小时一次。两份名单核对后通知恢复。请开启群机器人的签名校验。</p>
 <input type="password" id="hook" autocomplete="off" placeholder="Webhook 地址" aria-label="Webhook 地址">
 <input type="password" id="secret" autocomplete="off" placeholder="签名密钥" aria-label="签名密钥">
 <div class="actions">${btn('saveBot','保存机器人','outline sm')}${btn('testBot','发送测试','outline sm')}${btn('clearBot','移除','text danger')}</div>
 <div class="line"></div><p class="hint">关闭主窗口会收进托盘。要完全退出，请右键单击托盘图标并选择「退出程序」。</p>`);
}


function show(next,force=false){
 const changed=page!==next;page=next;main.dataset.page=page;
 document.querySelectorAll('[data-tab]').forEach(b=>b.classList.toggle('on',b.dataset.tab===page));
 $('h1').textContent=tabs[page];$('#simNotice').hidden=!S.demo;$('#schoolBtn').disabled=S.demo;$('#sidePrefs').disabled=S.demo;
 $('#sideDemo').innerHTML=icon('demo')+(S.demo?'重新演练':'离线演练');
 $('#datetime').textContent=iso(S.now).slice(0,10).replaceAll('-','.')+'   ·   北京时间 '+iso(S.now).slice(11,16);
 if(changed){window.scrollTo(0,0);draft=null;}
 if(page==='rules'){
    if(!changed&&!force&&draft)return;
    const y=$('.week')?.scrollTop??21*14;
    draft??=structuredClone(S.rules);
    main.innerHTML=rulesPage();highlight();$('.week').scrollTop=y;return;
 }
 const html=({home,records:recordsPage,diagnostics})[page]();
 if(paint!==html||changed||force){main.innerHTML=html;paint=html;}
}
function detail(id){
 const e=records.find(x=>x.row.id===id);if(!e)return;
 const excluded=!S.demo && !e.everRegistered&&!e.onHold&&e.state!=='excluded';
 box('讲座详情',`<h3>${esc(e.row.title)}</h3>
 ${pair('时间',moment(e.row.start)+' – '+moment(e.row.end))}${pair('地点',esc(e.row.venue||'未说明'))}
 ${pair('当前状态',esc(e.reason))}
 ${e.dispatchMs>=0?pair('发现至提交',e.dispatchMs+' ms'):''}
 ${excluded?btn('exclude','不再报名此场','outline danger sm','','data-id="'+esc(id)+'"'):''}
 <div class="line"></div>${entries(logs.filter(x=>x.id===id),true)}`);
}
document.addEventListener('click',e=>{
 const b=e.target.closest('button');if(!b||b.disabled||!S)return;
 if(b.matches('.cell') && e.detail===0){
   const k=+b.dataset.index;drag={from:k,saved:draft.slots,fill:!b.classList.contains('filled')};move(k);drag=null;return;
 }
 const {tab,act:a,id,group,val,key}=b.dataset;
 if(tab)return show(tab,true);
 if(tabs[a])return show(a,true);
 switch(a){
 case 'close':modal.close();break;
 case 'accept':{const job=pending;pending=null;modal.close();job?.();break;}
 case 'options':settings();break;
 case 'reenter':confirmAction('重开讲座页','将重新进入学校讲座页面，正在填写的登录内容会丢失。若学校要求验证，请先在学校窗口完成验证。','重开讲座页',()=>send('reenter'));break;
 case 'start':confirmAction('开启真实自动报名',esc(summary(S.rules))+'<br><br>将为当前账号自动提交所有符合条件的场次，包括时间互相重叠的场次。请先停用其他报名工具。','确认开启',()=>send('start'));break;
 case 'switch':confirmAction('切换学校账号','旧账号的记录将保留。新账号需要重新确认条件，不会自动开启报名。','切换账号',()=>send('switch'));break;
 case 'pick':
    if(group==='campus')draft.campuses=draft.campuses.includes(val)?draft.campuses.filter(x=>x!==val):[...draft.campuses,val];
    else draft[group]=val;
    show('rules',true);break;
 case 'add':case 'erase':rangeInput(a==='add');break;
 case 'empty':draft.slots=[];highlight();break;
 case 'reset':draft=null;show('rules',true);break;
 case 'apply':case 'preview':
    if(!draft.campuses.length)return toast('请至少选择一个地点或线上');
    if(draft.mode==='allow'&&!draft.slots.length)return toast('请选择至少一段允许时间');
    if(a==='preview')send(a,{rules:draft});
    else if(!S.bound)toast('请先在学校窗口登录，等名单核对后再应用');
    else {
      const copy=structuredClone(draft);
      confirmAction('确认报名条件',esc(summary(copy))+'<br><br>应用后将暂停报名。请回首页确认并开启。','应用条件',()=>{send('apply',{rules:copy});show('home',true);});
    }
    break;
 case 'detail':detail(id);break;
 case 'exclude':confirmAction('排除此场','以后不再自动报这场，学校已有记录不受影响。','确认排除',()=>send('exclude',{id}));break;
 case 'filter':filter=key;show(page,true);break;
 case 'logFilter':filterLogs=key;show(page,true);break;
 case 'savePrefs':{
    const prefs={startup:$('#autostart').checked,login:$('#autologin').checked,singleConsent:$('#singleConsent').checked};
    if(prefs.singleConsent&&!prefs.login)return toast('请先开启自动恢复登录，或取消结束旧会话的授权');
    if(prefs.singleConsent&&!S.singleConsent){
      confirmAction('允许自动结束旧电脑会话？','仅在本账号开启自动报名并出现学校「单处登录提示」时，点击「踢出以上会话并继续登录」。这可能使你正在使用的其他学校网页退出，未保存的内容可能丢失。','允许并保存',()=>send('prefs',prefs));
    }else{send('prefs',prefs);modal.close();}
    break;
 }
 case 'saveBot':send('bot',{hook:$('#hook').value,key:$('#secret').value});modal.close();modal.innerHTML='';break;
 case 'clearBot':confirmAction('移除机器人','删除本机当前账号的飞书配置。','确认移除',()=>send('clearBot'));break;
 case 'testBot':confirmAction('发送测试消息','会向已保存的飞书群发送一条测试消息。','发送',()=>send('testBot'));break;
 case 'forget':confirmAction('清除登录数据','暂停报名并删除学校窗口的登录与自动填充数据，讲座记录和筛选条件会保留。','确认清除',()=>send('forget'));break;
 case 'demo':case 'exitDemo':if(a==='demo'&&S.active)return toast('请先暂停自动报名');send(a);break;
 case 'check':case 'window':case 'pause':case 'export':send(a);break;
 }
});
chrome.webview.addEventListener('message',e=>{
 const m=e.data;
 if(m.preview){
   box('匹配预览',`<p class="hint">根据最近一次可报名列表预览，实际报名以最新数据为准。</p>${m.rows.map(x=>pair(esc(x.title),esc(x.reason))).join('')||'<div class="empty">目前没有可预览的讲座</div>'}`);return;
 }
 const changed=prevDemo!==m.demo;
 S=m;prevDemo=S.demo;
 if(m.logs)logs=m.logs;if(m.records)records=m.records;
 if(m.feedback)toast(m.feedback);
 if(changed){filter=filterLogs='all';draft=null;modal.close();}
 show(changed?'home':page,changed);
});
send('ready');
