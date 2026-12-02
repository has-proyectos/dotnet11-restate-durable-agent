let poller = null;
let isCrashed = false;

async function startBatch() {
  const id = document.getElementById('contractId').value.trim();
  const clientName = document.getElementById('clientName').value.trim();
  const clauses = document.getElementById('clausesInput').value
    .split('\n')
    .map(s => s.trim())
    .filter(Boolean);
  const simulateAiGlitchOnClause3 = document.getElementById('simGlitch').checked;

  isCrashed = false;
  document.getElementById('verdictBox').style.display = 'none';
  document.getElementById('btnRun').disabled = true;
  setAlert('⏳ Ejecutando auditoría durable... (La Cláusula #3 simulará un fallo de IA y Restate la recuperará)', 'warn');

  if (poller) clearInterval(poller);
  poller = setInterval(() => pollStatus(id), 1000);

  try {
    const res = await fetch(`/api/demo/evaluate/${encodeURIComponent(id)}`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ clientName, clauses, simulateAiGlitchOnClause3 })
    });
    if (!res.ok) throw new Error('HTTP Error');
    const data = await res.json();
    renderSnapshot(data);
  } catch (e) {
    // Si matamos el servidor .NET, el polling seguirá intentando hasta que vuelva
  } finally {
    document.getElementById('btnRun').disabled = false;
  }
}

async function crashServer() {
  setAlert('💥 ¡SEÑAL DE CAÍDA ENVIADA! El proceso .NET ha muerto. Ejecuta "dotnet run" en la terminal y observa cómo Restate retoma todo sin perder estado...', 'err');
  isCrashed = true;
  try {
    await fetch('/api/demo/crash', { method: 'POST' });
  } catch {}
}

async function pollStatus(id) {
  try {
    const res = await fetch(`/api/demo/status/${encodeURIComponent(id)}`);
    if (!res.ok) throw new Error('Offline');
    const data = await res.json();

    if (isCrashed) {
      isCrashed = false;
      setAlert('🔄 ¡SERVIDOR .NET RECUPERADO! Restate reanudó el flujo desde el último checkpoint sin repetir llamadas a la IA.', 'ok');
    }
    renderSnapshot(data);

    if (data.currentStage === '3_COMPLETED') {
      clearInterval(poller);
    }
  } catch {
    setAlert('🔴 SERVIDOR .NET CAÍDO (Sin conexión en puerto 9085). El estado sigue intacto en Restate. Ejecuta "dotnet run" para revivirlo...', 'err');
  }
}

function renderSnapshot(data) {
  document.getElementById('stageBadge').textContent = `${data.currentStage} (${data.completedClauses}/${data.totalClauses})`;

  if (!isCrashed) {
    if (data.currentStage === '3_COMPLETED') {
      setAlert(`✅ ${data.lastEventMessage}`, 'ok');
    } else if (data.currentStage === '2_CHECKPOINT_SAVED') {
      setAlert(`⚠️ ${data.lastEventMessage} (¡Presiona "Matar Servidor .NET" ahora para probar!)`, 'warn');
    }
  }

  const list = document.getElementById('clauseList');
  list.innerHTML = (data.results || []).map(r => {
    const cleanText = r.clauseText.replace(/^\d+\.\s*/, '');
    return `
      <div class="clause-item ${r.status === 'COMPLETED' ? 'done' : ''}" style="flex-direction:column; align-items:flex-start; gap:0.45rem;">
        <div style="font-weight:700; font-size:0.9rem; color:#0f172a; width:100%;">
          Cláusula #${r.index}: ${cleanText}
        </div>
        <div>
          <span class="pill ${r.severity}">Severidad: ${r.severity}</span>
        </div>
        <div style="font-size:0.85rem; color:#334155; width:100%; word-wrap:break-word;">
          <strong>Justificación:</strong> ${r.summary}
        </div>
      </div>
    `;
  }).join('');

  if (data.finalVerdict) {
    const vbox = document.getElementById('verdictBox');
    vbox.style.display = 'block';
    vbox.textContent = `⚖️ Veredicto Ejecutivo Consolidado: ${data.finalVerdict}`;
  }
}

function setAlert(msg, type = '') {
  const el = document.getElementById('statusAlert');
  el.textContent = msg;
  el.className = `alert ${type}`;
}
