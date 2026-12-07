import { useState } from 'react';
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query';
import { useForm, Controller } from 'react-hook-form';
import { zodResolver } from '@hookform/resolvers/zod';
import { z } from 'zod';
import { rolesApi, type PermissionDto } from '../api/roles';
import { apiErrorMessage } from '../lib/apiError';

const schema = z.object({
  name: z.string().min(2, 'Min 2 characters'),
  description: z.string().min(1, 'Required'),
  permissionIds: z.array(z.number()),
});
type FormData = z.infer<typeof schema>;

const EMPTY_FORM: FormData = { name: '', description: '', permissionIds: [] };

function groupByCategory(permissions: PermissionDto[] | undefined): Record<string, PermissionDto[]> {
  return (permissions ?? []).reduce<Record<string, PermissionDto[]>>((groups, p) => {
    (groups[p.category] ??= []).push(p);
    return groups;
  }, {});
}

export default function RolesPage() {
  const qc = useQueryClient();
  const [showCreate, setShowCreate] = useState(false);
  const [expandedRole, setExpandedRole] = useState<number | null>(null);

  const { data: roles, isLoading, isError } = useQuery({
    queryKey: ['roles'],
    queryFn: rolesApi.list,
  });

  const { data: permissions, isError: permissionsFailed } = useQuery({
    queryKey: ['permissions'],
    queryFn: rolesApi.permissions,
  });

  const { register, handleSubmit, control, reset, formState: { errors } } = useForm<FormData>({
    resolver: zodResolver(schema),
    defaultValues: EMPTY_FORM,
  });

  const createMutation = useMutation({
    mutationFn: rolesApi.create,
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['roles'] });
      closeCreate();
    },
  });

  const deleteMutation = useMutation({
    mutationFn: rolesApi.delete,
    onSuccess: () => qc.invalidateQueries({ queryKey: ['roles'] }),
  });

  const openCreate = () => {
    createMutation.reset();
    reset(EMPTY_FORM);
    setShowCreate(true);
  };

  const closeCreate = () => {
    setShowCreate(false);
    reset(EMPTY_FORM);
  };

  const permissionsByCategory = groupByCategory(permissions);

  return (
    <div>
      <div className="flex items-center justify-between mb-6">
        <h2 className="text-2xl font-bold text-gray-900">Roles & Permissions</h2>
        <button
          onClick={openCreate}
          className="bg-indigo-600 text-white px-4 py-2 rounded-lg text-sm font-medium hover:bg-indigo-700"
        >
          + New Role
        </button>
      </div>

      {deleteMutation.isError && (
        <p role="alert" className="mb-4 text-red-500 text-sm">
          {apiErrorMessage(deleteMutation.error, 'The role was not deleted.')}
        </p>
      )}

      {isLoading ? (
        <p className="text-gray-500">Loading...</p>
      ) : isError ? (
        <p role="alert" className="text-red-500 text-sm">Could not load the roles.</p>
      ) : roles?.length === 0 ? (
        <p className="text-gray-500 text-sm">No roles yet.</p>
      ) : (
        <div className="space-y-3">
          {roles?.map((role) => (
            <div key={role.id} className="bg-white rounded-xl shadow overflow-hidden">
              <div className="flex items-center justify-between px-6 py-4 hover:bg-gray-50">
                <button
                  type="button"
                  onClick={() => setExpandedRole(expandedRole === role.id ? null : role.id)}
                  aria-expanded={expandedRole === role.id}
                  className="flex flex-1 items-center gap-3 text-left"
                >
                  <span className="font-semibold text-gray-900">{role.name}</span>
                  {role.isSystemRole && (
                    <span className="text-xs bg-amber-100 text-amber-700 px-2 py-0.5 rounded-full">System</span>
                  )}
                  <span className={`text-xs px-2 py-0.5 rounded-full ${role.isActive ? 'bg-green-100 text-green-700' : 'bg-red-100 text-red-700'}`}>
                    {role.isActive ? 'Active' : 'Inactive'}
                  </span>
                  <span className="ml-auto text-sm text-gray-500">
                    {role.userCount} {role.userCount === 1 ? 'user' : 'users'} · {role.permissions.length} {role.permissions.length === 1 ? 'permission' : 'permissions'}
                  </span>
                </button>
                {!role.isSystemRole && (
                  <button
                    onClick={() => { if (confirm(`Delete role ${role.name}?`)) deleteMutation.mutate(role.id); }}
                    aria-label={`Delete ${role.name}`}
                    className="ml-4 text-red-500 hover:underline text-xs"
                  >
                    Delete
                  </button>
                )}
              </div>

              {expandedRole === role.id && (
                <div className="px-6 pb-4 border-t bg-gray-50">
                  <p className="text-sm text-gray-500 py-2">{role.description}</p>
                  <div className="flex flex-wrap gap-2 mt-2">
                    {role.permissions.length === 0 && <span className="text-xs text-gray-400">No permissions.</span>}
                    {role.permissions.map((p) => (
                      <span key={p.id} className="bg-white border text-gray-700 text-xs px-2 py-1 rounded-md" title={p.description}>
                        {p.name}
                      </span>
                    ))}
                  </div>
                </div>
              )}
            </div>
          ))}
        </div>
      )}

      {/* Create modal */}
      {showCreate && (
        <div className="fixed inset-0 bg-black/50 flex items-center justify-center z-50">
          <div className="bg-white rounded-xl shadow-2xl p-8 w-full max-w-2xl max-h-[90vh] overflow-y-auto">
            <h3 className="text-lg font-bold mb-5">New Role</h3>
            <form onSubmit={handleSubmit((d) => createMutation.mutate(d))} className="space-y-4">
              <div>
                <label htmlFor="role-name" className="text-sm font-medium">Role name</label>
                <input id="role-name" {...register('name')} className="mt-1 w-full border px-3 py-2 rounded-lg text-sm" />
                {errors.name && <p className="text-red-500 text-xs mt-1">{errors.name.message}</p>}
              </div>
              <div>
                <label htmlFor="role-description" className="text-sm font-medium">Description</label>
                <input id="role-description" {...register('description')} className="mt-1 w-full border px-3 py-2 rounded-lg text-sm" />
                {errors.description && <p className="text-red-500 text-xs mt-1">{errors.description.message}</p>}
              </div>

              <fieldset>
                <legend className="text-sm font-medium mb-2">Permissions</legend>
                {permissionsFailed && (
                  <p role="alert" className="text-red-500 text-xs">Could not load the permissions.</p>
                )}
                <Controller
                  name="permissionIds"
                  control={control}
                  render={({ field }) => (
                    <div className="space-y-4">
                      {Object.entries(permissionsByCategory).map(([category, perms]) => (
                        <div key={category}>
                          <p className="text-xs font-semibold text-gray-500 uppercase tracking-wide mb-2">{category}</p>
                          <div className="grid grid-cols-2 gap-2">
                            {perms.map((p) => (
                              <label key={p.id} className="flex items-center gap-2 text-sm cursor-pointer">
                                <input
                                  type="checkbox"
                                  checked={field.value.includes(p.id)}
                                  onChange={(e) => {
                                    if (e.target.checked) field.onChange([...field.value, p.id]);
                                    else field.onChange(field.value.filter((id) => id !== p.id));
                                  }}
                                  className="rounded"
                                />
                                <span title={p.description}>{p.name}</span>
                              </label>
                            ))}
                          </div>
                        </div>
                      ))}
                    </div>
                  )}
                />
              </fieldset>

              {createMutation.isError && (
                <p role="alert" className="text-red-500 text-sm">
                  {apiErrorMessage(createMutation.error, 'The role was not created.')}
                </p>
              )}

              <div className="flex gap-3 pt-2">
                <button
                  type="submit"
                  disabled={createMutation.isPending}
                  className="bg-indigo-600 text-white px-5 py-2 rounded-lg text-sm font-medium hover:bg-indigo-700 disabled:opacity-50"
                >
                  {createMutation.isPending ? 'Creating...' : 'Create role'}
                </button>
                <button type="button" onClick={closeCreate} className="border px-5 py-2 rounded-lg text-sm">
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
