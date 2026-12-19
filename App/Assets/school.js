/* Operates the normal student UI of the loaded school page. No HTTP client,
   password reads, credential extraction, cookie export or injected network hook. */
function lecturePage(cmd) {
  const reply = (kind, extra = {}) => ({kind,...extra});
  const text = e => (e?.textContent || '').normalize('NFKC').replace(/\s+/g,' ').trim();
  const shown = e => e?.isConnected && e.getClientRects().length > 0 &&
    getComputedStyle(e).visibility !== 'hidden' && !e.closest('[inert],[hidden]');
  const enabled = e => shown(e) && !e.disabled && !e.closest('[disabled],[aria-disabled="true"],.ant-btn-loading');
  const all = (q,scope=document) => [...scope.querySelectorAll(q)].filter(shown);
  if (window !== top || location.origin !== cmd.origin ||
      location.pathname !== cmd.path || location.search !== cmd.search) return reply('changed');
  if (cmd.action === 'login' || cmd.action === 'loginCheck' || cmd.action === 'singleConfirm') {
    if(location.hash)return reply('manual');
    const captions=all('button,input[type=button],input[type=submit],a[role=button],a').filter(el=>enabled(el)&&
      (text(el)||el.getAttribute('value')||'').replace(/\s/g,'')==='踢出以上会话并继续登录');
    if(captions.length||cmd.action==='singleConfirm'){
      // This is a separate consent from sign-in. No automatic choice on any other prompt.
      const page=(document.body?.innerText||'').normalize('NFKC').replace(/\s/g,'');
      if(captions.length!==1||!page.includes('单处登录提示')||!page.includes('当前账户已在其他PC端登录会话')||
         all('input[type=password],input[autocomplete="one-time-code"],input[id*=captcha i],input[placeholder*="验证码"],iframe[src*=captcha i],.geetest_panel').length)return reply('manual');
      if(cmd.action==='singleConfirm'){captions[0].click();return reply('invoked');}
      return reply('single');
    }
    if (all('input[autocomplete="one-time-code"],input[id*=captcha i],input[id*=verify i],input[name*=captcha i],input[id*=dynamicCode i],input[name*=otp i],input[placeholder*="验证码"],[role=dialog],iframe[src*=captcha i],.geetest_panel,.geetest_widget,.slider-verify,.captcha-slider').length) return reply('challenge');
    if(all('[role=alert],.authError,.error-msg,.error-tip,#showErrorTip,.form-error').some(e=>/密码错误|账号或密码|密码不正确|登录失败|账户锁定|尝试次数/.test(text(e))))return reply('rejected');
    const fields=all('input[type=password]');
    if(fields.length!==1||!enabled(fields[0]))return reply('manual');
    const field=fields[0],scope=field.form||document;
    if(field.form && field.form.hasAttribute('action')){
      try{if(new URL(field.form.action,location.href).origin!==location.origin)return reply('manual');}
      catch{return reply('manual');}
    }
    const isLogin=el=>enabled(el)&&/^(登录|立即登录|统一身份认证登录|Login|SignIn)$/i.test((text(el)||el.getAttribute('value')||el.getAttribute('aria-label')||'').replace(/\s/g,''));
    const preferred=all('#login_submit,#loginSubmit,#loginBtn,#pwdLoginBtn').filter(isLogin);
    const buttons=preferred.length?preferred:all('button,input[type=submit],input[type=button],a[role=button],.auth_login_btn',scope).filter(isLogin);
    if(buttons.length!==1)return reply('manual');
    if(buttons[0].form && field.form && buttons[0].form!==field.form)return reply('manual');
    if(buttons[0].hasAttribute('formaction')&&new URL(buttons[0].formAction,location.href).origin!==location.origin)return reply('manual');
    // Only browser state flags are inspected. Never access the password or copy its contents.
    const autofilled=[':autofill',':-webkit-autofill'].some(s=>{try{return field.matches(s);}catch{return false;}});
    if(!autofilled)return reply('unfilled');
    if(cmd.action==='loginCheck')return reply('ready');
    buttons[0].click();return reply('invoked');
  }
  if(new URLSearchParams(location.search).get('role')!=='1'||
     new URLSearchParams(location.search).get('dm')!=='kycg_xsjz_xs')return reply('changed');
  const components=new Set();
  const anchors=new Set();
  for (const el of document.querySelectorAll('#app,.ant-table-wrapper,.ant-table,.ant-card,.ant-tabs-tabpane,table,button')) {
    for(let node=el;node&&!anchors.has(node);node=node.parentElement)anchors.add(node);
  }
  for(const node of anchors) {
    for(let vm=node.__vue__,i=0;vm&&i++<35;vm=vm.$parent)
      if(!vm._isDestroyed&&vm.$el?.isConnected)components.add(vm);
  }
  function find(name){
    const list=[...components].filter(x=>x.$options?.name===name&&String(x.role)==='1');
    return list.length===1?list[0]:null;
  }
  const personal=find('KycgXsjzXsbmList'), available=find('KycgXsjzXsbmJzList');
  if(!personal||personal.url?.list!=='/ky/kycgXsjzXsbm/list')return reply('notReady');
  const identity=()=>{
    const info=personal.$store?.getters?.userInfo || (typeof personal.userInfo==='function'?personal.userInfo():null);
    const id=String(info?.id||'');
    return /^[A-Za-z0-9_-]{1,128}$/.test(id)?id:'';
  };
  const owner=identity();
  if(!owner)return reply('noAccount');
  if(cmd.owner && owner!==cmd.owner)return reply('account');
  if(cmd.action==='probe')return reply('ready',{owner});
  const dialogs=all('[role=dialog],.ant-modal');
  const modal=dialogs.find(el=>all('th',el).some(e=>text(e)==='讲座联系人'));
  if(dialogs.some(el=> !modal || (!el.contains(modal)&&!modal.contains(el)))||
     all('.ant-popover[role=tooltip] .ant-popover-buttons').length) return reply('blocked');
  if(cmd.action==='open'){
    if(available && modal)return reply('ready');
    if(available || personal.xsjzVisible || personal.loading)return reply('busy');
    const buttons=all('button',personal.$el).filter(b=>enabled(b)&&text(b)==='讲座报名');
    if(buttons.length!==1)return reply('notReady');
    buttons[0].click();return reply('busy');
  }
  const list=cmd.personal?personal:available;
  if (!list || (!cmd.personal && (!modal||list.url?.list!=='/ky/kycgXsjzXsbm/listXsjz')))return reply('notReady');
  if(list.loading) return reply('busy');
  if(cmd.action==='query'){
    if(!list.ipagination||typeof list.loadData!=='function'||!Number.isInteger(cmd.page)||cmd.page<1||cmd.page>100)
      return reply('format');
    // Refresh using the current page's list operation and student role.
    list.ipagination.current=cmd.page;
    list.loadData();
    return reply('invoked');
  }
  if(cmd.action==='apply'){
    if(!modal || !Array.isArray(available.dataSource))return reply('notReady');
    const match=available.dataSource.filter(r=>String(r.id)===cmd.id);
    if(match.length!==1 || String(match[0].mc||'').trim()!==cmd.title)return reply('changed');
    const rows=all('tr[data-row-key]',modal).filter(r=>r.getAttribute('data-row-key')===cmd.id);
    const links=rows.flatMap(r=>all('a,button',r)).filter(e=>text(e)==='报名'&&enabled(e));
    if(links.length!==1||identity()!==cmd.owner)return reply('blocked');
    links[0].click();return reply('invoked');
  }
  return reply('blocked');
}
