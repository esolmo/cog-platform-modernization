import { useState } from 'react';
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query';
import { useForm } from 'react-hook-form';
import { zodResolver } from '@hookform/resolvers/zod';
import { z } from 'zod';
import { configApi, type SystemConfigDto } from '../api/config';
import { apiErrorMessage } from '../lib/apiError';

const schema = z.object({
  key: z.string().min(1, 'Required'),
  value: z.string(),
  category: z.string().min(1, 'Required'),
  description: z.string(),
  isEncrypted: z.boolean(),
});
type FormData = z.infer<typeof schema>;

const EMPTY_FORM: FormData = { key: '', value: '', category: '', description: '', isEncrypted: false };

export default function SystemConfigPage() {
  const qc = useQueryClient();
  const [selectedCategory, setSelectedCategory] = useState('');
  const [showForm, setShowForm] = useState(false);
  const [editItem, setEditItem] = useState<SystemConfigDto | null>(null);

  // Every setting, filtered here: the category buttons come from the whole list, so choosing
  // one no longer hides the others (they were built from the filtered list).
  const { data: configs, isLoading, isError } = useQuery({
    queryKey: ['config'],
    queryFn: configApi.list,
  });

  const { register, handleSubmit, reset, formState: { errors } } = useForm<FormData>({
    resolver: zodResolver(schema),
    defaultValues: EMPTY_FORM,
  });

  const upsertMutation = useMutation({
    mutationFn: configApi.upsert,
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['config'] });
      closeForm();
    },
  });

  const deleteMutation = useMutation({
    mutationFn: configApi.delete,
    onSuccess: () => qc.invalidateQueries({ queryKey: ['config'] }),
  });

  const openForm = (item: SystemConfigDto | null) => {
    setEditItem(item);
    upsertMutation.reset();
    reset(item
      // An encrypted value is never sent here: the box starts blank, and blank keeps it.
      ? { key: item.key, value: item.isEncrypted ? '' : item.value, category: item.category, description: item.description, isEncrypted: item.isEncrypted }
      : EMPTY_FORM);
    setShowForm(true);
  };

  const closeForm = () => {
    setShowForm(false);
    setEditItem(null);
    reset(EMPTY_FORM);
  };

  const categories = [...new Set(configs?.map((c) => c.category) ?? [])];
  const shown = (configs ?? []).filter((c) => !selectedCategory || c.category === selectedCategory);

  return (
    <div>
      <div className="flex items-center justify-between mb-6">
        <h2 className="text-2xl font-bold text-gray-900">System Configuration</h2>
        <button
          onClick={() => openForm(null)}
          className="bg-indigo-600 text-white px-4 py-2 rounded-lg text-sm font-medium hover:bg-indigo-700"
        >
          + Add Setting
        </button>
      </div>

      {/* Category filter */}
      <div className="flex gap-2 mb-4 flex-wrap">
        <button
          onClick={() => setSelectedCategory('')}
          aria-pressed={!selectedCategory}
          className={`px-3 py-1 rounded-full text-sm ${!selectedCategory ? 'bg-indigo-600 text-white' : 'bg-gray-200 text-gray-700'}`}
        >
          All
        </button>
        {categories.map((cat) => (
          <button
            key={cat}
            onClick={() => setSelectedCategory(cat)}
            aria-pressed={selectedCategory === cat}
            className={`px-3 py-1 rounded-full text-sm ${selectedCategory === cat ? 'bg-indigo-600 text-white' : 'bg-gray-200 text-gray-700'}`}
          >
            {cat}
          </button>
        ))}
      </div>

      {deleteMutation.isError && (
        <p role="alert" className="mb-4 text-red-500 text-sm">
          {apiErrorMessage(deleteMutation.error, 'The setting was not deleted.')}
        </p>
      )}

      {isLoading ? (
        <p className="text-gray-500">Loading...</p>
      ) : isError ? (
        <p role="alert" className="text-red-500 text-sm">Could not load the settings.</p>
      ) : (
        <div className="bg-white rounded-xl shadow overflow-hidden">
          <table className="w-full text-sm">
            <thead className="bg-gray-50 border-b">
              <tr>
                <th className="px-4 py-3 text-left font-medium text-gray-600">Key</th>
                <th className="px-4 py-3 text-left font-medium text-gray-600">Value</th>
                <th className="px-4 py-3 text-left font-medium text-gray-600">Category</th>
                <th className="px-4 py-3 text-left font-medium text-gray-600">Description</th>
                <th className="px-4 py-3 text-left font-medium text-gray-600">Actions</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-gray-100">
              {shown.length === 0 && (
                <tr>
                  <td colSpan={5} className="px-4 py-8 text-center text-gray-500">No settings found.</td>
                </tr>
              )}
              {shown.map((cfg) => (
                <tr key={cfg.id} className="hover:bg-gray-50">
                  <td className="px-4 py-3 font-mono text-gray-900">{cfg.key}</td>
                  <td className="px-4 py-3 text-gray-600">
                    {cfg.isEncrypted ? <span className="text-gray-400 italic">[encrypted]</span> : cfg.value}
                  </td>
                  <td className="px-4 py-3">
                    <span className="bg-blue-100 text-blue-700 text-xs px-2 py-0.5 rounded-full">{cfg.category}</span>
                  </td>
                  <td className="px-4 py-3 text-gray-500 text-xs max-w-xs truncate">{cfg.description}</td>
                  <td className="px-4 py-3">
                    <button onClick={() => openForm(cfg)} aria-label={`Edit ${cfg.key}`} className="text-indigo-600 hover:underline text-xs mr-3">Edit</button>
                    <button
                      onClick={() => { if (confirm(`Delete key "${cfg.key}"?`)) deleteMutation.mutate(cfg.key); }}
                      aria-label={`Delete ${cfg.key}`}
                      className="text-red-500 hover:underline text-xs"
                    >
                      Delete
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {/* Form modal */}
      {showForm && (
        <div className="fixed inset-0 bg-black/50 flex items-center justify-center z-50">
          <div className="bg-white rounded-xl shadow-2xl p-8 w-full max-w-lg">
            <h3 className="text-lg font-bold mb-5">{editItem ? 'Edit Setting' : 'New Setting'}</h3>
            <form onSubmit={handleSubmit((d) => upsertMutation.mutate(d))} className="space-y-4">
              <div>
                <label htmlFor="config-key" className="text-sm font-medium">Key</label>
                <input id="config-key" {...register('key')} readOnly={!!editItem} className="mt-1 w-full border px-3 py-2 rounded-lg text-sm" />
                {errors.key && <p className="text-red-500 text-xs mt-1">{errors.key.message}</p>}
              </div>
              <div>
                <label htmlFor="config-value" className="text-sm font-medium">Value</label>
                {editItem?.isEncrypted && <p className="text-xs text-gray-400">Leave blank to keep the current value.</p>}
                <input id="config-value" {...register('value')} className="mt-1 w-full border px-3 py-2 rounded-lg text-sm" />
              </div>
              <div className="grid grid-cols-2 gap-4">
                <div>
                  <label htmlFor="config-category" className="text-sm font-medium">Category</label>
                  <input id="config-category" {...register('category')} className="mt-1 w-full border px-3 py-2 rounded-lg text-sm" />
                  {errors.category && <p className="text-red-500 text-xs mt-1">{errors.category.message}</p>}
                </div>
                <div className="flex items-end">
                  <label className="flex items-center gap-2 text-sm cursor-pointer">
                    <input type="checkbox" {...register('isEncrypted')} className="rounded" />
                    <span>Encrypted</span>
                  </label>
                </div>
              </div>
              <div>
                <label htmlFor="config-description" className="text-sm font-medium">Description</label>
                <input id="config-description" {...register('description')} className="mt-1 w-full border px-3 py-2 rounded-lg text-sm" />
              </div>

              {upsertMutation.isError && (
                <p role="alert" className="text-red-500 text-sm">
                  {apiErrorMessage(upsertMutation.error, 'The setting was not saved.')}
                </p>
              )}

              <div className="flex gap-3 pt-2">
                <button
                  type="submit"
                  disabled={upsertMutation.isPending}
                  className="bg-indigo-600 text-white px-5 py-2 rounded-lg text-sm font-medium hover:bg-indigo-700 disabled:opacity-50"
                >
                  {upsertMutation.isPending ? 'Saving...' : 'Save'}
                </button>
                <button type="button" onClick={closeForm} className="border px-5 py-2 rounded-lg text-sm">
                  Cancel
                </button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
}
