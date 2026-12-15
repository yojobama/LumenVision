(function(){
var b=document.querySelector('button.menu'),n=document.getElementById('sidenav');
if(b&&n){b.addEventListener('click',function(){var o=n.classList.toggle('open');b.setAttribute('aria-expanded',o)});}
document.querySelectorAll('pre').forEach(function(pre){
  var code=pre.querySelector('code');if(!code||!navigator.clipboard)return;
  var c=document.createElement('button');c.type='button';c.className='copy';c.textContent='Copy';c.setAttribute('aria-label','Copy code');
  c.addEventListener('click',function(){navigator.clipboard.writeText(code.innerText).then(function(){c.textContent='Copied';setTimeout(function(){c.textContent='Copy'},1500)},function(){c.textContent='Press Ctrl+C'})});
  pre.appendChild(c);
});
})();
