import { useEffect, useMemo, useState } from 'react';
import { api, errorMessage } from '../api.js';
import './manualCheckIn.css';

/** Button + panel that lets the professor mark an enrolled student present by hand (student without a phone). */
export default function ManualCheckIn({ sessionId, onDone }) {
  const [open, setOpen] = useState(false);
  const [list, setList] = useState(null);       // null = loading
  const [filter, setFilter] = useState('');
  const [error, setError] = useState('');
  const [notice, setNotice] = useState('');
  const [busyId, setBusyId] = useState(null);

  const load = async () => {
    try {
      const { data } = await api.get(`/api/sessions/${sessionId}/absent`);
      setList(data);
    } catch (e) {
      setError(errorMessage(e));
      setList([]);
    }
  };

  useEffect(() => {
    if (!open) return;
    setList(null);
    setError('');
    load();
  }, [open, sessionId]);

  const mark = async (s) => {
    if (!window.confirm(`Mark ${s.fullName} (${s.universityId}) as present for this session?`)) return;
    setBusyId(s.studentId);
    setError('');
    setNotice('');
    try {
      const { data } = await api.post(`/api/sessions/${sessionId}/manual-checkin`, { studentId: s.studentId });
      setNotice(`${data.fullName} was marked ${data.status === 'Late' ? 'late' : 'present'}.`);
      setList((l) => (l ?? []).filter((x) => x.studentId !== s.studentId));
      onDone?.();
    } catch (e) {
      setError(errorMessage(e));
      if (e.response?.status === 409) { load(); onDone?.(); }   // already checked in some other way
    } finally {
      setBusyId(null);
    }
  };

  const shown = useMemo(() => {
    const q = filter.trim().toLowerCase();
    const all = list ?? [];
    return q ? all.filter((s) => s.fullName.toLowerCase().includes(q) || s.universityId.toLowerCase().includes(q)) : all;
  }, [list, filter]);

  return (
    <div className="manual">
      <button type="button" className="btn" onClick={() => setOpen((o) => !o)}>
        {open ? 'Close manual check-in' : '+ Add student manually'}
      </button>

      {open && (
        <div className="manual-panel">
          <p className="muted">For a student who has no phone right now: find them below and mark them present.</p>
          <input placeholder="Search by name or university ID" value={filter} onChange={(e) => setFilter(e.target.value)} autoFocus />
          {notice && <div className="manual-notice" role="status">{notice}</div>}
          {error && <div className="manual-error" role="alert">{error}</div>}
          <div className="manual-list">
            {list === null && <p className="muted">Loading...</p>}
            {list !== null && shown.length === 0 && (
              <p className="muted">{list.length === 0 ? 'Everyone enrolled has already checked in.' : 'No student matches your search.'}</p>
            )}
            {shown.map((s) => (
              <div className="manual-row" key={s.studentId}>
                <div>{s.fullName}<small>{s.universityId}</small></div>
                <button type="button" className="btn primary small" disabled={busyId === s.studentId} onClick={() => mark(s)}>
                  {busyId === s.studentId ? 'Saving...' : 'Mark present'}
                </button>
              </div>
            ))}
          </div>
        </div>
      )}
    </div>
  );
}
