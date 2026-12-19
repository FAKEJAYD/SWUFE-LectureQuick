// The guide edits the same rules and settings as the dashboard. Only the final
// confirmation can start the engine. Changing accounts discards all unsaved fields.
const guideLabels=['连接学校','报名条件','飞书提醒','确认开启'];
let stage=0,botStatus='',accepted=false,received=false,testing=false,resumeGuide=false;
const readable=()=>S.bound&&S.canRead&&!['account','fault','auth','limited'].includes(S.state);
function go(step){
 stage=step;drag=null;
 show(step===2?'rules':'setup',true);
 window.scrollTo(0,0);
}
function navigate(tab){
 if(tab==='rules'&&(stage||S.setup||!S.approved)&&!S.active)return go(S.bound?2:1);
 stage=0;show(tab,true);
}
function progress(){
 const list=$('#progress');
 list.hidden=!stage;
 $('.folio').hidden=!!stage;
 $('#guideBtn').classList.toggle('current',!!stage);
 if(list.dataset.step===String(stage))return;
 list.dataset.step=stage;
 list.innerHTML=stage?guideLabels.map((title,k)=>`<li class="${k+1<stage?'done':''}" ${k+1===stage?'aria-current="step"':''}><i>${k+1<stage?icon('ok'):pad(k+1)}</i><span>${title}</span></li>`).join(''):'';
}
function connectStep(){
 const ready=readable(),mismatch=S.state==='account',idle=S.state==='idle',warn=['auth','account','fault','limited'].includes(S.state);
 const title=ready?'两份名单<em>已核对</em>':mismatch?'请确认<em>学校账号</em>':idle?'先登录<em>学校账号</em>':warn?headline(info[S.state]):'正在<em>核对名单</em>';
 const text=ready?`已读到可报名列表和本人名单。当前有 ${Number(S.count)} 场讲座，报名尚未开启。`:
   mismatch?'检测到另一个学校账号。切换后需要重新确认条件，原账号的记录会保留。':
   idle?'用本人的学校账号登录 WebVPN。现在只读取名单，最后一步确认后才会提交报名。':
   S.state==='limited'?'学校要求降低频率。下次允许查询时间 '+moment(S.nextRetry):esc(S.status||'请在学校窗口完成登录，等两份名单更新。');
 const mainAction=ready?btn('nextRules',S.setup&&S.approved?'继续配置飞书':'设置报名条件','primary','arrow'):
   mismatch?btn('switch','确认切换账号','primary'):btn('window',idle?'连接学校':'打开学校窗口','primary','open');
 return `<section class="hero start-paper ${ready?'running':warn?'warn':''}"><div class="lead">
 <div class="eyebrow"><i class="dot"></i>${ready?'已连接 · 只读检查':idle?'西南财经大学 · 研究生讲座':esc(info[S.state])}</div>
 <h2>${title}</h2><p>${text}</p>
 <div class="actions">${mainAction}${ready&&S.setup&&S.approved?btn('editRules','修改条件'):!idle&&!ready&&!mismatch?btn('check','检查连接','outline','refresh'):btn('options','本机设置','outline','options')}
 ${warn&&!mismatch&&S.state!=='limited'?btn('reenter','重开讲座页','text'):''}</div></div>
 <div class="engraving" aria-hidden="true"></div></section>
 <div class="split guide-notes"><section class="panel"><h2>登录后，回到这里</h2>
 <p>如果停在学校工作台，进入研究生系统学生端，打开「查看学术讲座」。切回讲座快报，等页面显示「两份名单已核对」。</p></section>
 <section class="panel"><h2>需要自动恢复登录？</h2><p>在自己的电脑上，可先到「本机设置」允许浏览器保存密码并恢复登录。扫码和验证码仍需本人处理。</p></section></div>`;
}
function feishuStep(){
 const configured=S.bot;
 return `<div class="guide-body"><section><div class="head"><h2>飞书<em>提醒</em></h2>${pill(configured?'已配置':'选配',configured?'':'gray')}</div>
 <p>报名确认、需要本人验证或断线恢复时，消息会发到你选的群。</p>
 <div id="botPanel"><div id="editor" ${configured?'hidden':''}>
 <label for="botUrl">Webhook 地址</label><input type="password" id="botUrl" autocomplete="off" placeholder="粘贴群机器人的 Webhook 地址">
 <label for="botToken">签名密钥</label><input type="password" id="botToken" autocomplete="off" placeholder="粘贴同一个机器人的签名密钥">
 <div class="actions">${btn('saveBot','保存机器人','primary')}${configured?btn('cancelEdit','取消修改','text'):''}</div></div>
 <div id="testPanel" ${configured?'':'hidden'}>
 <h3>在手机上核对群消息</h3>
 <p>向已保存的群发送一条「讲座快报 · 消息测试」。每分钟最多一次。</p>
 <div class="actions">${btn('testBot','发送测试','primary','send')}${btn('editBot','修改机器人','text')}</div></div>
 <p class="response" role="status" id="botResponse"></p></div>
 <div class="actions next-actions">${btn('received','手机已收到，继续','primary','arrow','hidden')}
 ${btn('skipBot',configured?'保留配置，继续':'暂不配置，继续','outline')}${btn('editRules','上一步','text')}</div></section>
 <aside><h3>${configured?'手机没收到？':'地址和密钥在哪里？'}</h3>
 ${configured?`<ol><li>先打开飞书群，找「讲座快报 · 消息测试」。</li><li>群里有消息，检查群免打扰、手机通知权限和电脑在线时的提醒设置。</li><li>群里没消息，核对地址、签名密钥、关键词和电脑时间。</li></ol>`:
 `<ol><li>电脑飞书打开私人群，点「… → 设置 → 群机器人」。</li><li>选已有机器人，或点「添加机器人 → 自定义机器人」，复制 Webhook 地址。</li><li>在「安全设置」开启签名校验，保存后复制密钥。</li></ol>`}
 <details><summary>谁能看到通知？</summary>群成员能看到讲座标题、时间和地点。请使用私人群。密钥仅加密保存在本机，绑定当前学校账号。</details></aside></div>`;
}
function updateBot(){
 if(!$('#botResponse'))return;
 $('#botResponse').textContent=testing?'正在发送，请稍候…':botStatus;
 $('[data-act=received]').hidden=!accepted||!S.bot;
 $('#testPanel button').disabled=testing;
 $('#testPanel [data-act=editBot]').disabled=testing;
 $('#botPanel [data-act=saveBot]').disabled=testing;
 $('[data-act=skipBot]').disabled=testing;
}
function reviewStep(){
 const ok=readable()&&S.approved;
 return `<div class="guide-body"><section><div class="head"><h2>核对<em>报名条件</em></h2>${btn('editRules','修改条件','text','rules')}</div>
 <p class="rule-note">${esc(summary(S.rules))}</p>
 <div class="review">${pair('学校名单',ok?'两份名单已核对':'等待核对')}${pair('飞书提醒',S.bot?(received?'本人已确认收到':accepted?'飞书已接收，手机待确认':'已配置，收件待确认'):'未配置')}
 ${pair('自动恢复登录',S.autoLogin?'已开启':'未开启')}</div>
 <div class="actions next-actions">${ok?btn('start','开启自动报名','primary','play'):btn('connectStep','重新核对名单','primary','refresh')}${btn('backBot','上一步','outline')}${btn('options','本机设置','text')}</div></section>
 <aside><h3>开启后会真实提交</h3><p>符合条件的场次都会尝试，时间互相重叠的也会报。地点或形式未标明时也可能提交。</p>
 <p>请先停用其他报名工具，保持电脑唤醒并联网。报名结果以学校本人名单为准。</p></aside></div>`;
}
function setupPage(){return stage===1?connectStep():stage===3?feishuStep():reviewStep()}

send('ready');
