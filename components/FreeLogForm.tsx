"use client";
import { useState } from "react";
import type { Task } from "@/components/TaskForm";

const NEW = "__new__";

interface Props {
  tasks: Task[];
  seconds: number;
  onSave: (taskId: string | null, name: string) => void;
}

export function FreeLogForm({ tasks, seconds, onSave }: Props) {
  const [selected, setSelected] = useState(NEW);
  const [name, setName] = useState("");
  const isNew = selected === NEW;
  const canSave = !isNew || name.trim().length > 0;

  function handleSubmit(e: React.FormEvent) {
    e.preventDefault();
    if (!canSave) return;
    onSave(isNew ? null : selected, name);
  }

  return (
    <form onSubmit={handleSubmit} className="flex flex-col gap-3 w-full">
      <span className="text-sm text-center text-[#555]">
        Tiempo libre: {Math.floor(seconds / 60)}m {seconds % 60}s. ¿Qué hiciste?
      </span>
      <select
        value={selected}
        onChange={(e) => setSelected(e.target.value)}
        className="w-full px-3 py-2 rounded-lg border border-border bg-background text-sm focus:outline-none focus:ring-1 focus:ring-ring"
      >
        <option value={NEW}>Nueva tarea…</option>
        {tasks.map((t) => (
          <option key={t.id} value={t.id}>{t.name}</option>
        ))}
      </select>
      {isNew && (
        <input
          autoFocus
          type="text"
          placeholder="Nombre de la tarea"
          value={name}
          onChange={(e) => setName(e.target.value)}
          className="w-full px-3 py-2 rounded-lg border border-border bg-background text-sm focus:outline-none focus:ring-1 focus:ring-ring"
        />
      )}
      <button
        type="submit"
        disabled={!canSave}
        className="w-full py-3 rounded-xl font-semibold text-sm bg-[#E8A0A0] text-[#1a1a1a] disabled:opacity-50 active:scale-95 transition-all"
      >
        Guardar y continuar
      </button>
    </form>
  );
}
