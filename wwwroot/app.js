const $=id=>document.getElementById(id),v=$('view'),path=location.pathname
const esc=s=>String(s).replaceAll('&','&amp;').replaceAll('<','&lt;').replaceAll('"','&quot;')
const size=n=>n<1024?n+' Б':n<1048576?(n/1024).toFixed(1)+' КБ':(n/1048576).toFixed(2)+' МБ'
function warn(message){$('msg').textContent=message;setTimeout(()=>$('msg').textContent='',5000)}
window.onunhandledrejection=e=>warn(e.reason.message)
async function api(url,method='GET',data){
 const r=await fetch('/api/'+url,{method,headers:{'Content-Type':'application/json'},body:JSON.stringify(data)})
 if(!r.ok)throw Error(({401:'Проверьте логин и пароль',403:'Нет доступа',404:'Файл не найден',429:'Слишком много запросов'})[r.status]||await r.json().catch(()=>null)||'Ошибка запроса')
 return r.json().catch(()=>null)
}
const panel=html=>v.innerHTML='<section>'+html+'</section>'
const base='files/'
async function start(){
 if(path.startsWith('/share/')){
 v.innerHTML='<form><small>ПУБЛИЧНАЯ ССЫЛКА</small><h1>Вам передали файл</h1><button>↓ Скачать файл</button></form>'
 v.querySelector('form').onsubmit=async e=>{
 e.preventDefault()
 const r=await fetch('/api'+path)
 if(!r.ok)return warn('Ссылка истекла или исчерпан лимит')
 const link=document.createElement('a')
 link.download=decodeURIComponent(r.headers.get('content-disposition').split("filename*=UTF-8''").pop())
 link.href=URL.createObjectURL(await r.blob());link.click();setTimeout(()=>URL.revokeObjectURL(link.href),30000)
 };return
 }
 const me=await api('me').catch(()=>null)
 if(!me){
 const reg=path==='/register'
 if(!reg&&path!='/login')history.replaceState({},'','/login')
 v.innerHTML=`<form><small>ФАЙЛООБМЕННИК</small><h1>${reg?'Регистрация':'Вход'}</h1>
 <input required placeholder="Логин" id="login" autocomplete="username"><input type="password" required id="pass" placeholder="Пароль">
 <span>От 8 символов, заглавная и строчная латинские буквы, цифра и спецсимвол.</span>
 <button>${reg?'Создать аккаунт':'Войти →'}</button><a href="/${reg?'login':'register'}">${reg?'Уже есть аккаунт? Войти':'Зарегистрироваться'}</a></form>`
 v.querySelector('form').onsubmit=async e=>{
 e.preventDefault();const data={username:$('login').value.trim(),password:$('pass').value}
 if(reg)await api('auth/register','POST',data)
 await api('auth/login','POST',data);location.href='/files'
 };return
 }
 $('menu').innerHTML=`<span>${esc(me.name)}</span><a href="/files">Файлы</a>${me.admin?'<a href="/admin">Управление</a>':''}<a id="exit">Выйти</a>`
 $('exit').onclick=async()=>{await api('auth/logout','POST');location.href='/login'}
 if(path==='/admin')return admin(me)
 if(path==='/files/upload')return upload()
 if(path.startsWith('/files/'))return detail(path.slice(1))
 panel(`<nav><h1 class="grow">${me.admin?'Все файлы':'Мои файлы'}</h1><a class="btn" href="/files/upload">＋ Загрузить</a></nav>
 <nav><input id="q" class="grow" placeholder="Поиск по имени"><select id="sort"><option value="date">Сначала новые</option><option value="name">По имени</option><option value="size">По размеру</option></select></nav><div id="rows"></div><nav><button id="prev">←</button><span id="num"></span><button id="next">→</button></nav>`)
 let page=1,seq=0,timer
 async function list(){
 const n=++seq,{items,total}=await api('files?'+new URLSearchParams({q:$('q').value,sort:$('sort').value,page}))
 if(n!==seq)return
 $('rows').innerHTML=items.map(f=>`<div class="row"><small>${esc(f.name.split('.').pop().toUpperCase())}</small><a class="grow" href="/files/${f.id}">${esc(f.name)}</a><span>${size(f.size)} · ${new Date(f.uploadedAt).toLocaleDateString('ru')}</span><a href="/api/files/${f.id}/download">↓ Скачать</a></div>`).join('')||'<p>Файлов нет</p>'
 $('num').textContent=page+' / '+Math.max(1,Math.ceil(total/10));$('prev').disabled=page===1;$('next').disabled=page*10>=total
 }
 $('prev').onclick=()=>{page--;list()};$('next').onclick=()=>{page++;list()}
 $('sort').onchange=$('q').oninput=()=>{page=1;clearTimeout(timer);timer=setTimeout(list,250)}
 list()
}
function upload(){
 panel(`<h1>Загрузка файлов</h1><div id="drop"><svg viewBox="0 0 64 64" fill="none" stroke="#ff4459" stroke-width="4" stroke-linecap="round"><path d="M32 41V8M17 23L32 8L47 23M8 39V50Q8 56 14 56H50Q56 56 56 50V39"/></svg>
 <strong>Перетащите файлы сюда</strong><p>PDF, JPG, PNG, ZIP · до 100 МБ каждый</p><label class="btn">Выбрать файлы<input hidden type="file" multiple id="pick" accept=".pdf,.jpg,.jpeg,.png,.zip"></label></div><div id="queue"></div><p><a href="/files">К списку файлов →</a></p>`)
 $('pick').onchange=e=>send(e.target.files)
 $('drop').ondragover=e=>e.preventDefault()
 $('drop').ondrop=e=>{e.preventDefault();send(e.dataTransfer.files)}
 function send(files){for(const f of files){
 const row=document.createElement('div');$('queue').append(row)
 row.innerHTML=`<p>${esc(f.name)} · <span>0%</span></p><progress max="100"></progress>`
 const xhr=new XMLHttpRequest(),data=new FormData();data.append('file',f)
 const status=row.querySelector('span')
 xhr.open('POST','/api/files')
 xhr.upload.onprogress=e=>{const n=Math.round(e.loaded/e.total*100);row.querySelector('progress').value=n;status.textContent=n+'%'}
 xhr.onloadend=()=>status.textContent=xhr.status===200?'100% · Загружено':'Ошибка загрузки · '+xhr.status
 xhr.send(data)
 }}
}
async function detail(url){
 const f=await api(url)
 panel(`<small>СВЕДЕНИЯ О ФАЙЛЕ</small><h1>${esc(f.name)}</h1><p>${size(f.size)} · ${f.mimeType} · SHA-256<br>${f.sha256}</p>
 <nav><a class="btn" href="/api/${url}/download">↓ Скачать</a><a id="rename">Переименовать</a><a id="del">Удалить</a></nav>
 ${f.token?`<p>Осталось скачиваний — ${f.remaining}. Удаление файла — ${new Date(f.expiresAt).toLocaleString('ru')}</p><nav><input class="grow" readonly id="link" value="${location.origin}/share/${f.token}"><button id="copy">Копировать</button><a id="cancel">Отозвать</a></nav>`:''}
 <p>После истечения срока файл удаляется. Новая ссылка заменяет прежнюю.</p>
 <nav><label>Часов<input id="hours" type="number" value="24" min="1" max="8760"></label><label>Скачиваний<input id="count" type="number" value="5" min="1" max="10000"></label><button id="share">Поделиться</button></nav>`)
 $('rename').onclick=async()=>{const name=prompt('Новое имя',f.name);if(name){await api(url,'PATCH',{name});location.reload()}}
 $('del').onclick=async()=>{if(confirm('Удалить файл?')){await api(url,'DELETE');location.href='/files'}}
 $('share').onclick=async()=>{await api(url+'/share','POST',{hours:+$('hours').value,downloads:+$('count').value});location.reload()}
 if(f.token){
 $('copy').onclick=async()=>{await navigator.clipboard.writeText($('link').value);warn('Скопировано')}
 $('cancel').onclick=async()=>{await api(url+'/share','DELETE');location.reload()}
 }
}
async function admin(me){
 const [s,users,j]=await Promise.all(['stats','users','journal'].map(x=>api('admin/'+x)))
 panel(`<h1>Управление</h1><p>Пользователей — ${s.users} · Файлов — ${s.files} · Занято — ${size(s.bytes)} · Скачиваний — ${s.downloads}</p>`+
 users.map((u,i)=>`<div class="row"><strong class="grow">${esc(u.userName)}</strong>${u.userName===me.name?'Вы':`<button data-i="${i}">${u.blocked?'Разблокировать':'Заблокировать'}</button>`}</div>`).join('')+
 '<h2>Журнал</h2>'+j.map(x=>`<p>${new Date(x.at).toLocaleString('ru')} · ${esc(x.actor)} · ${x.ip} · ${x.action} · ${x.fileId}</p>`).join(''))
 v.querySelectorAll('button').forEach(btn=>btn.onclick=async()=>{const u=users[btn.dataset.i];await api('admin/users/'+u.id,'PATCH',{blocked:!u.blocked});admin(me)})
}
start()
