(() => {
 const prefix='profile-manager-for-claude:', root=document.documentElement;
 const read=k=>{try{return localStorage.getItem(prefix+k)}catch{return null}};
 const write=(k,v)=>{try{localStorage.setItem(prefix+k,v)}catch{}};
 root.dataset.theme=read('theme')==='light'?'light':'dark';
 document.addEventListener('DOMContentLoaded',()=>{
   const links=[...document.querySelectorAll('a[data-lang]')];
   const preferred=links.find(a=>a.dataset.lang===read('lang'));
   if(location.protocol!=='file:' && root.lang==='en' && preferred && preferred.dataset.lang!=='en' && !location.hash){location.replace(preferred.href);return}
   links.forEach(a=>a.addEventListener('click',()=>write('lang',a.dataset.lang)));
   document.querySelector('#theme')?.addEventListener('click',()=>{root.dataset.theme=root.dataset.theme==='light'?'dark':'light';write('theme',root.dataset.theme)});
   for(const button of document.querySelectorAll('.copy-hash')){
     const code=button.parentElement.querySelector('code');
     const label=button.querySelector('span');
     const initial=label.textContent;
     let timer;
     button.addEventListener('click',async()=>{
       try{await navigator.clipboard.writeText(code.textContent)}
       catch{
         const range=document.createRange();range.selectNodeContents(code);
         const selected=window.getSelection();selected.removeAllRanges();selected.addRange(range);
         if(!document.execCommand('copy'))return;
       }
       label.textContent=button.dataset.done;
       clearTimeout(timer);timer=setTimeout(()=>label.textContent=initial,1800);
     });
   }
   const menu=document.querySelector('.language');
   document.addEventListener('click',e=>{if(menu&&!menu.contains(e.target))menu.open=false});
   document.addEventListener('keydown',e=>{if(e.key==='Escape'&&menu?.open){menu.open=false;menu.querySelector('summary').focus()}});
 });
})();