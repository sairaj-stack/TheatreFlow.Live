(() => {
'use strict';
const $ = id => document.getElementById(id);
const fmt = value => `₹${Number(value).toLocaleString('en-IN')}`;
const state = { movies: [], shows: [], movieId: 'm1', showId: 's1', selected: new Set(), booking: null, tab: 'book', lastMetrics: null };
const paths = { hold:['nodeApps','nodeGateway','nodeBooking','nodeAggregator'],confirmed:['nodePayment','nodeWorker','nodeAggregator'],failed:['nodePayment','nodeAggregator'],notification:['nodeWorker'],expired:['nodeAggregator'] };
const api = async (url, opts) => {
    const response = await fetch(url, { ...opts, headers: { 'Content-Type': 'application/json', ...(opts?.headers || {}) } });
    const data = await response.json();
    if (!response.ok) throw new Error(data.error || 'Request failed.');
    return data;
};
function switchTab(tab) {
  state.tab = tab;
  document.querySelectorAll('.page').forEach(el => el.classList.toggle('active', el.id === tab));
  document.querySelectorAll('[data-tab]').forEach(el => { const active=el.dataset.tab===tab; el.classList.toggle('active', active); el.setAttribute('aria-pressed', String(active)); });
  if(tab==='architecture') loadMetrics();
  window.scrollTo({ top:0, behavior:'smooth' });
}
function drawMovies() {
 $('movies').replaceChildren(...state.movies.map(movie => {
   const btn=document.createElement('button'); btn.type='button'; btn.className=`movie ${movie.color.toLowerCase()} ${state.movieId===movie.id?'active':''}`; btn.setAttribute('aria-pressed',state.movieId===movie.id?'true':'false');
   const emoji=document.createElement('span'); emoji.className='poster'; emoji.textContent=movie.poster;
   const category=document.createElement('span'); category.className='category'; category.textContent=movie.genre;
   const title=document.createElement('strong'); title.textContent=movie.title;
   const info=document.createElement('small'); info.textContent=`${movie.duration}   ·   ${movie.rating}`;
   btn.append(emoji,category,title,info); btn.addEventListener('click', () => { state.movieId=movie.id; state.showId=state.shows.find(s=>s.movieId===movie.id)?.id; state.selected.clear(); state.booking=null; $('paymentActions').hidden=true; setStatus(''); drawMovies(); drawShows(); loadSeats(); }); return btn;
 }));
}
function drawShows() {
 const select=$('showSelect');select.replaceChildren();
 state.shows.filter(s=>s.movieId===state.movieId).forEach(show=>{ const opt=document.createElement('option');opt.value=show.id;opt.textContent=`${show.theatre} · ${show.screen} · ${show.time} · ${fmt(show.price)}`;select.appendChild(opt); });
 select.value=state.showId; updateSummary();
}
function updateSummary() {
 const movie=state.movies.find(m=>m.id===state.movieId), show=state.shows.find(s=>s.id===state.showId);
 $('summaryMovie').textContent=movie?`${movie.title} · ${show?.theatre || ''}`:'Choose a movie';
 $('selectedSeats').textContent=[...state.selected].sort().join(', ') || 'None selected';
 $('count').textContent=state.selected.size;
 $('unitPrice').textContent=fmt(show?.price||0);
 $('total').textContent=fmt((show?.price||0)*state.selected.size);
 $('reserve').disabled=!state.selected.size||!!state.booking;
}
async function loadSeats() {
 if(!state.showId)return;
 const showId=state.showId;
 try {
 const seats=await api(`/api/shows/${encodeURIComponent(showId)}/seats`);
 if(showId!==state.showId)return;
 const blocked=new Set(seats.filter(s=>s.status!=='available').map(s=>s.id));
 for(const selected of state.selected)if(blocked.has(selected))state.selected.delete(selected);
 const grid=$('seats');grid.replaceChildren();
 for(let row=0;row<6;row++) {
   const letter=String.fromCharCode(65+row), label=document.createElement('span');label.className='row-label';label.textContent=letter;grid.appendChild(label);
   for(let number=1;number<=10;number++){
     const id=`${letter}${number}`, seat=seats.find(s=>s.id===id);
     const btn=document.createElement('button'); btn.type='button';btn.className=`seat ${state.selected.has(id)?'selected':seat?.status||'available'}`;
     btn.textContent=number;btn.title=`Seat ${id} · ${seat?.status||'unknown'}`;btn.setAttribute('aria-label',btn.title);btn.setAttribute('aria-pressed',String(state.selected.has(id)));btn.disabled=!seat||seat.status!=='available'||!!state.booking;
     btn.addEventListener('click',()=>{if(state.selected.has(id))state.selected.delete(id);else if(state.selected.size<8)state.selected.add(id);else return setStatus('Maximum 8 seats allowed.','error');updateSummary();loadSeats();});grid.appendChild(btn);
   }
 }
 updateSummary();
 } catch(error){setStatus(error.message,'error')}
}
function setStatus(message,kind='') {const el=$('bookingStatus');el.textContent=message;el.className=`status-box ${kind}`;}
function resetBooking(){state.booking=null;state.selected.clear();$('paymentActions').hidden=true;updateSummary();loadSeats();}
async function reserve() {
 const customer=$('customer').value.trim();if(!customer)return setStatus('Please enter your name.','error');
 $('reserve').disabled=true;
 try { state.booking=await api('/api/bookings/hold',{method:'POST',body:JSON.stringify({showId:state.showId,seats:[...state.selected],customer})});setStatus(`Seats reserved under ${state.booking.id}. Complete the demo payment.`, 'success'); $('paymentActions').hidden=false; updateSummary();startTimer(); }
 catch(error){setStatus(error.message,'error');state.selected.clear();loadSeats()}
}
function startTimer(){clearInterval(window.bookingInterval);const tick=()=>{if(!state.booking)return;const seconds=Math.max(0,Math.ceil((Date.parse(state.booking.expiresAtUtc)-Date.now())/1000));$('timer').textContent=`Hold expires in ${Math.floor(seconds/60)}:${String(seconds%60).padStart(2,'0')}`;if(seconds<=0){clearInterval(window.bookingInterval);setStatus('Your seat hold expired. Select seats again.','error');resetBooking();}};tick();window.bookingInterval=setInterval(tick,1000);}
async function pay(approve) {
 if(!state.booking)return;
 $('pay').disabled=true;$('decline').disabled=true;
 try {const booking=await api('/api/payments/demo',{method:'POST',body:JSON.stringify({bookingId:state.booking.id,approve})});if(booking.status==='confirmed')setStatus(`✓ Booking confirmed! ${booking.id} · ${booking.seats.join(', ')} · ${fmt(booking.amount)}. This is a demo transaction.`, 'success');else setStatus('Payment simulation failed. Your seats have been released.','error');resetBooking();}
 catch(error){setStatus(error.message,'error');resetBooking()}
 finally{$('pay').disabled=false;$('decline').disabled=false;}
}
async function loadMetrics(){try{displayMetrics(await api('/api/metrics'));}catch{}}
function displayMetrics(data){state.lastMetrics=data;$('metricRequests').textContent=data.requestCount;$('metricBooked').textContent=data.confirmed;$('metricHeld').textContent=data.held;$('metricRevenue').textContent=fmt(data.revenue);const parent=$('activities');parent.replaceChildren(...data.activity.slice(0,30).map(a=>{const div=document.createElement('div');div.className=`activity ${a.type}`;const strong=document.createElement('strong');strong.textContent=a.service.toUpperCase();const p=document.createElement('p');p.textContent=a.message;const time=document.createElement('time');time.textContent=new Date(a.timeUtc).toLocaleTimeString('en-IN');div.append(strong,p,time);return div;}));}
function animateFlow(data){$('flowLabel').textContent=data.route||'Live system event';let nodes=paths[data.action]||['nodeGateway'];nodes.forEach((id,index)=>setTimeout(()=>{const node=$(id);if(node){node.classList.add('pulse');setTimeout(()=>node.classList.remove('pulse'),850)}},index*220));}
function startLive(){
 if(!window.signalR){$('connection').textContent='Polling mode';return;}
 const connection=new signalR.HubConnectionBuilder().withUrl('/hubs/live').withAutomaticReconnect().build();
 connection.on('seatsChanged',showId=>{if(showId===state.showId)loadSeats()});
 connection.on('metricsChanged',displayMetrics);
 connection.on('flow',animateFlow);
 connection.onreconnecting(()=>{$('connection').textContent='Reconnecting…'});
 connection.onreconnected(()=>{$('connection').textContent='● Live connected';loadMetrics();loadSeats()});
 connection.start().then(()=>{$('connection').textContent='● Live connected';loadMetrics()}).catch(()=>{$('connection').textContent='Polling mode'});
}
async function boot(){
 document.querySelectorAll('[data-tab]').forEach(el=>el.addEventListener('click',()=>switchTab(el.dataset.tab)));
 $('openArchitecture').addEventListener('click',()=>switchTab('architecture'));
 $('showSelect').addEventListener('change',e=>{state.showId=e.target.value;state.selected.clear();state.booking=null;$('paymentActions').hidden=true;setStatus('');loadSeats();});
 $('reserve').addEventListener('click',reserve);$('pay').addEventListener('click',()=>pay(true));$('decline').addEventListener('click',()=>pay(false));
 $('reset').addEventListener('click',async()=>{if(!confirm('Reset all demo bookings for every connected visitor?'))return;await api('/api/demo/reset',{method:'POST'});loadSeats();loadMetrics();});
 try {const catalog=await api('/api/catalog');state.movies=catalog.movies;state.shows=catalog.shows;drawMovies();drawShows();await loadSeats();await loadMetrics();startLive();setInterval(()=>{if(state.tab==='architecture')loadMetrics();if(state.tab==='book')loadSeats()},5000);}
 catch(error){setStatus(`Unable to connect to server: ${error.message}`,'error');}
}
boot();
})();
