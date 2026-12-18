const paths = {
 users:'M15 21v-2a5 5 0 0 0-5-5H7a5 5 0 0 0-5 5v2 M12 7a3.5 3.5 0 1 1-7 0 3.5 3.5 0 1 1 7 0 M16 4a3.5 3.5 0 0 1 0 7 M17 14q5 1 5 7',
 files:'M2 7V4h8l3 3h9v13H2z M2 10h20',
 download:'M12 3v12 M7 10l5 5 5-5 M3 15v6h18v-6',
 link:'M10 13a5 5 0 0 1 0-7l3-3a5 5 0 0 1 7 7l-2 2 M14 11a5 5 0 0 1 0 7l-3 3a5 5 0 0 1-7-7l2-2',
 cpu:'M5 5h14v14H5z M9 9h6v6H9z M9 2v3m6-3v3M9 19v3m6-3v3M2 9h3m-3 6h3M19 9h3m-3 6h3',
 memory:'M2 5h20v13H2z M6 9v4m4-4v4m4-4v4m4-4v4M5 18v2m5-2v2m4-2v2m5-2v2',
 refresh:'M21 10A9 9 0 1 0 20 16M21 4v6h-6'
}
const icon = name => `<svg viewBox="0 0 24 24" aria-hidden="true" fill="none" stroke="currentColor" stroke-linecap="round" stroke-linejoin="round" stroke-width="1.8"><path d="${paths[name]}"/></svg>`
const $ = id => document.getElementById(id)
const num = (x, digits=1) => x.toLocaleString('ru-RU',{maximumFractionDigits:digits})
const size = n => {
 if (n == null) return '—'
 const i = Math.min(4, Math.floor(Math.log(Math.max(1,n))/Math.log(1024)))
 return num(n/1024**i)+' '+['Б','КБ','МБ','ГБ','ТБ'][i]
}
const time = d => new Date(d).toLocaleTimeString('ru-RU')
const duration = s => [s>=86400?Math.floor(s/86400)+' д.':'',s>=3600?Math.floor(s/3600)%24+' ч':'',Math.floor(s/60)%60+' мин',s%60+' с'].filter(Boolean).join(' ')
const badge = (label,style='') => `<span class="pill ${style}">${label}</span>`
const pairs = rows => '<dl class="facts">'+rows.map(([k,v])=>`<dt>${k}</dt><dd>${v}</dd>`).join('')+'</dl>'
const tile = (name,label,value,sub) => `<article class="box"><span class="symbol">${icon(name)}</span><h2>${label}</h2><strong>${num(value)}</strong><span>${sub}</span></article>`

function overview(s,minutes){
 const {api,cleanup}=s
 const used=s.capacity && s.available!=null ? Math.max(0,100*(1-s.available/s.capacity)) : null
 return `${s.alerts.length?`<div class="box issues"><h2>Проблемы · ${s.alerts.length}</h2>${s.alerts.map(a=>'<p>'+a+'</p>').join('')}</div>`:''}
 <div class="grid kpis">
 ${tile('users','Пользователи',s.users,'Заблокировано · '+s.blocked)}
 ${tile('files','Файлы',s.files,'Объём · '+size(s.bytes))}
 ${tile('download','Скачивания',s.downloads,'За 24 часа · '+s.dailyDownloads)}
 ${tile('link','Активные ссылки',s.links,'Истекают за 24 ч · '+s.expiring)}
 </div>
 <div class="between interval"><h2>Ресурсы приложения</h2>
 <div class="ranges">${[5,15,60].map(m=>`<button data-minutes="${m}" aria-pressed="${minutes===m}">${m===60?'1 ч':m+' мин'}</button>`).join('')}</div></div>
 <div class="grid charts" id="charts"></div>
 <div class="grid lower">
 <article class="box"><h2>Состояние сервисов</h2>${pairs([
  ['ASP.NET Core',badge('Работает')],['SQLite',badge('Доступна')],
  ['Каталог загрузок',s.folderReady?badge('Доступен'):badge('Недоступен','bad')],
  ['Очистка',cleanup?badge((cleanup.success?'Успешно':'Ошибка')+' · '+time(cleanup.at),cleanup.success?'':'bad'):badge('Ожидание','pending')],
  ['Время работы',duration(s.uptime)]
 ])}</article>
 <article class="box"><h2>API за 5 минут</h2>${pairs([
  ['Запросы',num(api.count)],['Ответы 2xx / 3xx',num(api.count-api.clientErrors-api.serverErrors)],
  ['Ошибки 4xx',api.clientErrors?badge(api.clientErrors,'pending'):0],
  ['Ошибки 5xx',api.serverErrors?badge(api.serverErrors,'bad'):0],
  ['Среднее время ответа',api.latency==null?'—':num(api.latency)+' мс']
 ])}</article>
 <article class="box"><h2>Диск сервера</h2>
 <strong class="volume">${size(s.available)}</strong> <span>свободно</span>
 <div class="bar"><i style="width:${used??0}%"></i></div>
 ${pairs([['Занято',used==null?'—':num(used)+' %'],['Всего',size(s.capacity)],['Файлы mi5a',size(s.bytes)]])}</article>
 </div>`
}

// Use actual sample timestamps, including periods with no readings.
function plot(samples,key,title,color){
 const format = n => key==='cpu'?num(n,3)+' %':size(n)
 const card=document.createElement('article')
 card.className='box chart'
 card.style.setProperty('--plot',color)
 const values=samples.map(s=>s[key])
 card.innerHTML=`<div class="between"><h2 class="line">${icon(key)}${title}</h2><strong>${samples.length?format(values.at(-1)):'—'}</strong></div>`
 if(samples.length<2){
  card.innerHTML+='<div class="empty">Собираем измерения каждые 5 секунд…</div>'
  return card
 }
 const times=samples.map(s=>Date.parse(s.at))
 const first=times[0],last=times.at(-1)
 const step=key==='cpu'?0.01:1048576
 const min=Math.min(...values), max=Math.max(...values)
 const low=key==='cpu'?0:Math.max(0,Math.floor((min-step)/step)*step)
 const high=Math.ceil((max+Math.max(step,(max-low)*.1))/step)*step
 const xs=times.map(t=>(t-first)/Math.max(1,last-first)*500)
 const ys=values.map(n=>130*(high-n)/(high-low))
 const segments=[]
 xs.forEach((x,i)=>{
  if(!i || times[i]-times[i-1]>10000) segments.push({start:x,points:[]})
  segments.at(-1).points.push(x+','+ys[i])
  segments.at(-1).end=x
 })
 const ticks=[0,1,2,3]
 card.innerHTML+=`<div class="frame">
 ${ticks.map(i=>`<span class="axis" style="top:${i*100/3}%">${format(high-i*(high-low)/3)}</span>`).join('')}
 <svg class="plot" viewBox="0 0 500 130" preserveAspectRatio="none" role="img" aria-label="${title}, от ${format(min)} до ${format(max)}">
 <defs><linearGradient id="${key}Fill" x1="0" y1="0" x2="0" y2="1"><stop stop-color="${color}" stop-opacity=".4"/><stop offset="1" stop-color="${color}" stop-opacity=".02"/></linearGradient></defs>
 ${ticks.map(i=>`<path d="M0 ${i*130/3}H500" stroke="#ffffff21" stroke-dasharray="4 4"/>`).join('')}
 ${segments.map(g=>`<polygon points="${g.start},130 ${g.points.join(' ')} ${g.end},130" fill="url(#${key}Fill)"/>
 <polyline points="${g.points.join(' ')}" fill="none" stroke="${color}" stroke-width="2" vector-effect="non-scaling-stroke" stroke-linejoin="round"/>`).join('')}
 <circle cx="500" cy="${ys.at(-1)}" r="3.5" fill="${color}"/></svg>
 <div class="tip" hidden><span></span></div></div>
 <div class="times">${ticks.map(i=>`<time>${time(first+(last-first)*i/3)}</time>`).join('')}</div>`
 const frame=card.querySelector('.frame'),tip=card.querySelector('.tip')
 frame.onpointermove=e=>{
  const rect=frame.getBoundingClientRect(),x=(e.clientX-rect.left)/rect.width*500
  const i=xs.reduce((best,n,index)=>Math.abs(n-x)<Math.abs(xs[best]-x)?index:best,0)
  tip.style.left=xs[i]/5+'%'
  tip.classList.toggle('flip',xs[i]>250)
  tip.firstChild.textContent=time(times[i])+' · '+format(values[i])
  tip.hidden=false
 }
 frame.onpointerleave=()=>tip.hidden=true
 return card
}

export function dashboard(me,{api,esc,warn}){
 document.body.classList.add('monitor')
 document.title='Мониторинг · mi5a'
 const tabs={monitor:'Обзор',users:'Пользователи',journal:'Журнал'}
 const actions={upload:'Загрузка',download:'Скачивание',delete:'Удаление'}
 let current='monitor',minutes=5,snapshot,records=[],version=0,busy=false
 $('view').innerHTML=`<div class="between">
 <div class="line"><h1>Мониторинг</h1><div id="health"></div></div>
 <div class="tools"><time id="stamp"></time><label><input id="auto" type="checkbox" checked>Авто · 5 с</label>
 <button class="line" id="refresh">${icon('refresh')} Обновить</button></div></div>
 <div class="tabs">${Object.entries(tabs).map(([k,t])=>`<button data-tab="${k}">${t}</button>`).join('')}</div>
 <div id="failure" role="alert"></div><div id="content"></div>`
 function charts(){
  const data=snapshot.series.filter(s=>Date.parse(s.at)>Date.parse(snapshot.now)-minutes*60000)
  $('charts').replaceChildren(plot(data,'cpu','CPU процесса','#ff4766'),plot(data,'memory','Память процесса','#8daaff'))
 }
 function renderRows(){
  const q=$('filter').value.trim().toLowerCase(),mode=$('kind').value
  const users=current==='users'
  const rows=records.filter(r=>{
   const fields=users?[r.userName]:[r.actor,r.ip,r.fileId,r.fileName]
   return (!mode || mode===(users?(r.blocked?'blocked':'active'):r.action)) &&
     fields.some(f=>String(f??'').toLowerCase().includes(q))
  })
  $('found').textContent=rows.length+' / '+records.length
  $('bodyRows').innerHTML=rows.map(r=>{
   if(users) return `<tr><td><strong class="name">${esc(r.userName)}</strong></td><td>${r.admin?'Admin':'User'}</td>
    <td>${r.blocked?badge('Заблокирован','bad'):badge('Активен')}</td><td>${r.files}</td><td>${size(r.bytes)}</td>
    <td>${r.userName===me.name?'Вы':`<button data-user="${esc(r.id)}">${r.blocked?'Разблокировать':'Заблокировать'}</button>`}</td></tr>`
   const when=new Date(r.at.endsWith('Z')?r.at:r.at+'Z')
   return `<tr><td>${when.toLocaleString('ru-RU')}</td><td>${esc(r.actor)}</td>
    <td>${badge(actions[r.action]??esc(r.action),r.action==='delete'?'bad':'')}</td>
    <td><span class="name" title="${esc(r.fileId)}">${esc(r.fileName??r.fileId)}</span></td><td>${esc(r.ip)}</td></tr>`
  }).join('')||'<tr><td class="empty" colspan="6">Нет записей</td></tr>'
 }
 function table(){
  const users=current==='users'
  const heads=users?['Логин','Роль','Статус','Файлы','Объём','Действие']:['Дата и время','Пользователь','Операция','Файл или ID','IP']
  const options=users?{active:'Активные',blocked:'Заблокированные'}:actions
  $('content').innerHTML=`<article class="box"><div class="between tabletop">
   <h2>${users?'Пользователи':'Последние 100 операций'} <span id="found"></span></h2>
   <div class="line"><input type="search" id="filter" placeholder="${users?'Поиск по логину':'Файл, логин или IP'}">
   <select aria-label="Фильтр" id="kind"><option value="">${users?'Все статусы':'Все операции'}</option>
   ${Object.entries(options).map(([k,v])=>`<option value="${k}">${v}</option>`).join('')}</select></div></div>
   <div class="tablewrap"><table><thead><tr>${heads.map(h=>'<th>'+h+'</th>').join('')}</tr></thead><tbody id="bodyRows"></tbody></table></div></article>`
  $('filter').oninput=$('kind').onchange=renderRows
 }
 async function refresh(){
  const id=++version
  busy=true
  try{
   const result=await api('admin/'+current)
   if(id!==version)return
   $('failure').textContent=''
   $('stamp').textContent='Обновлено '+time(Date.now())
   if(current==='monitor'){
    snapshot=result
    $('health').innerHTML=result.alerts.length?badge('Проблемы · '+result.alerts.length,'pending'):badge('В норме')
    $('content').innerHTML=overview(snapshot,minutes)
    charts()
   }else{
    records=result
    renderRows()
   }
  }catch{
   if(id!==version)return
   $('health').innerHTML=badge('Нет данных','bad')
   $('failure').textContent='Не удалось обновить данные. Проверьте соединение и вход в аккаунт. Предыдущие показания могут быть устаревшими.'
  }finally{
   if(id===version)busy=false
  }
 }
 function select(tab){
  current=tab
  records=[]
  $('health').innerHTML=''
  $('stamp').textContent=''
  $('content').innerHTML='<div class="empty">Загрузка…</div>'
  document.querySelectorAll('[data-tab]').forEach(b=>b.setAttribute('aria-pressed',b.dataset.tab===current))
  if(current!=='monitor')table()
  refresh()
 }
 $('view').addEventListener('click',async e=>{
  const btn=e.target.closest('button')
  if(!btn)return
  if(btn.dataset.tab)select(btn.dataset.tab)
  if(btn.dataset.minutes){
   minutes=Number(btn.dataset.minutes)
   document.querySelectorAll('[data-minutes]').forEach(b=>b.setAttribute('aria-pressed',b===btn))
   charts()
  }
  if(btn.dataset.user){
   const u=records.find(x=>x.id===btn.dataset.user)
   if(!u||!confirm((u.blocked?'Разблокировать ':'Заблокировать ')+u.userName+'?'))return
   btn.disabled=true
   try{
    await api('admin/users/'+u.id,'PATCH',{blocked:!u.blocked})
    await refresh()
   }catch(err){btn.disabled=false;warn(err.message)}
  }
 })
 $('refresh').onclick=refresh
 $('auto').onchange=()=>{if($('auto').checked)refresh()}
 setInterval(()=>{if(!document.hidden && !busy && $('auto').checked)refresh()},5000)
 select(current)
}
