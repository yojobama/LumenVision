(function(){
var b=document.querySelector('button.menu'),n=document.getElementById('sidenav');
if(b&&n){b.addEventListener('click',function(){var o=n.classList.toggle('open');b.setAttribute('aria-expanded',o)});}
document.querySelectorAll('pre').forEach(function(pre){
  var code=pre.querySelector('code');if(!code||!navigator.clipboard)return;
  var c=document.createElement('button');c.type='button';c.className='copy';c.textContent='Copy';c.setAttribute('aria-label','Copy code');
  c.addEventListener('click',function(){navigator.clipboard.writeText(code.innerText).then(function(){c.textContent='Copied';setTimeout(function(){c.textContent='Copy'},1500)},function(){c.textContent='Press Ctrl+C'})});
  pre.appendChild(c);
});

var q=document.getElementById('q'),list=document.getElementById('results'),idx=null,sel=-1,shown=[];
if(q&&list){
  function load(){return idx?Promise.resolve(idx):fetch('assets/search-index.json').then(function(r){return r.json()}).then(function(d){idx=d;return d}).catch(function(){idx=[];return idx})}
  function esc(s){return s.replace(/[&<>"]/g,function(c){return{'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;'}[c]})}
  function close(){list.hidden=true;q.setAttribute('aria-expanded','false');sel=-1}
  function mark(){[].forEach.call(list.children,function(li,i){li.setAttribute('aria-selected',i===sel)})}
  function snippet(x,words){var l=x.toLowerCase(),p=-1;for(var i=0;i<words.length;i++){p=l.indexOf(words[i]);if(p>=0)break}
    if(p<0)return esc(x.slice(0,90));var s=Math.max(0,p-30),e=Math.min(x.length,p+80);return(s?'&hellip;':'')+esc(x.slice(s,e))+(e<x.length?'&hellip;':'')}
  function run(){
    var v=q.value.trim().toLowerCase();if(!v){close();return}
    var words=v.split(/\s+/);
    load().then(function(d){
      var r=[];d.forEach(function(e){var h=e.h.toLowerCase(),tt=e.t.toLowerCase(),x=e.x.toLowerCase(),s=0;
        for(var i=0;i<words.length;i++){var w=words[i],a=h.indexOf(w)>=0,c=tt.indexOf(w)>=0,b=x.indexOf(w)>=0;if(!a&&!b&&!c)return;s+=(a?6:0)+(c?(e.h===''?8:1):0)+(b?1:0)}
        r.push([s,e])});
      r.sort(function(a,b){return b[0]-a[0]});shown=r.slice(0,8).map(function(z){return z[1]});
      list.innerHTML=shown.length?shown.map(function(e,i){return'<li role="option" id="r'+i+'"><a href="'+e.p+(e.a?'#'+e.a:'')+'"><b>'+esc(e.h||e.t)+'</b>'+(e.h?'<small>'+esc(e.t)+'</small>':'')+'<span>'+snippet(e.x,words)+'</span></a></li>'}).join(''):'<li class="none">No results</li>';
      list.hidden=false;q.setAttribute('aria-expanded','true');sel=-1;
    });
  }
  q.addEventListener('input',run);q.addEventListener('focus',function(){load();if(q.value.trim())run()});
  q.addEventListener('keydown',function(ev){
    if(ev.key==='Escape'){close();q.blur()}
    else if(ev.key==='ArrowDown'&&shown.length){ev.preventDefault();sel=(sel+1)%shown.length;mark()}
    else if(ev.key==='ArrowUp'&&shown.length){ev.preventDefault();sel=(sel-1+shown.length)%shown.length;mark()}
    else if(ev.key==='Enter'&&shown.length){var a=list.children[sel<0?0:sel].querySelector('a');if(a)location.href=a.getAttribute('href')}
  });
  document.addEventListener('click',function(ev){if(!ev.target.closest('.search'))close()});
  document.addEventListener('keydown',function(ev){if(ev.key==='/'&&!/^(INPUT|TEXTAREA|SELECT)$/.test(document.activeElement.tagName)){ev.preventDefault();q.focus()}});
}
})();
