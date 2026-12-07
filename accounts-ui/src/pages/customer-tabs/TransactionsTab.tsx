import { useForm } from 'react-hook-form';
import { zodResolver } from '@hookform/resolvers/zod';
import { z } from 'zod';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { format } from 'date-fns';
import { createTransaction } from '../../api/accountsApi';
import { useEffect, useMemo } from 'react';
import { useAuthStore } from '../../stores/authStore';
import { useAccountsAccess } from '../../lib/useAccountsAccess';
import type { TransactionCode } from '../../lib/access';
import type { PagedResult, Transaction } from '../../types/accounts';
import { apiErrorMessage } from '../../lib/apiError';

const transactionSchema = z.object({
  code:          z.enum(['Credit', 'Debit']),
  type:          z.string().min(1, 'Type is required'),
  amount:        z.number().positive('Amount must be positive'),
  description:   z.string().optional(),
  reference:     z.string().optional(),
  paymentMethod: z.string().optional(),
});

type TransactionFormData = z.infer<typeof transactionSchema>;

const TRANSACTION_CODES: TransactionCode[] = ['Credit', 'Debit'];

const TRANSACTION_TYPES = [
  { value: 'Cash',             label: 'Cash' },
  { value: 'Wire',             label: 'Wire' },
  { value: 'Check',            label: 'Check' },
  { value: 'BankTransfer',     label: 'Bank Transfer' },
  { value: 'FreePlay',         label: 'Free Play' },
  { value: 'CreditAdjustment', label: 'Credit Adjustment' },
  { value: 'ManualCorrection', label: 'Manual Correction' },
];

interface TransactionsTabProps {
  customerId:   number;
  transactions: PagedResult<Transaction> | undefined;
}

export default function TransactionsTab({ customerId, transactions }: TransactionsTabProps) {
  const queryClient = useQueryClient();
  const loginName   = useAuthStore((s) => s.loginName) ?? 'unknown';
  const { canPostTransactions, canPost } = useAccountsAccess();
  // Offer only what the user may post: a cashier sees cash movements, not adjustments.
  const allowedCodes = TRANSACTION_CODES.filter((c) => TRANSACTION_TYPES.some((t) => canPost(c, t.value)));

  const {
    register,
    handleSubmit,
    reset,
    watch,
    setValue,
    formState: { errors },
  } = useForm<TransactionFormData>({
    resolver: zodResolver(transactionSchema),
    defaultValues: { code: allowedCodes[0] ?? 'Credit', type: 'Cash', amount: 0 },
  });

  const selectedCode = watch('code');
  const selectedType = watch('type');
  const allowedTypes = useMemo(
    () => TRANSACTION_TYPES.filter((t) => canPost(selectedCode, t.value)),
    [canPost, selectedCode],
  );
  const firstAllowedType = allowedTypes[0]?.value;
  useEffect(() => {
    if (firstAllowedType && !allowedTypes.some((t) => t.value === selectedType))
      setValue('type', firstAllowedType);
  }, [allowedTypes, firstAllowedType, selectedType, setValue]);

  const mutation = useMutation({
    mutationFn: (data: TransactionFormData) =>
      createTransaction({ ...data, customerId, enteredBy: loginName }),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['transactions', customerId] });
      queryClient.invalidateQueries({ queryKey: ['customer', customerId] });
      reset();
    },
  });

  return (
    <div className="space-y-6">
      {/* New transaction form */}
      {canPostTransactions && (
      <div className="bg-white rounded-lg shadow p-6">
        <h2 className="text-base font-semibold text-gray-800 mb-4">New Transaction</h2>
        <form onSubmit={handleSubmit((data) => mutation.mutate(data))} className="grid grid-cols-2 gap-4">
          <div>
            <label htmlFor="txn-code" className="block text-sm font-medium text-gray-700 mb-1">Code</label>
            <select
              id="txn-code"
              {...register('code')}
              className="w-full border border-gray-300 rounded-md px-3 py-2 text-sm"
            >
              {allowedCodes.map((c) => <option key={c} value={c}>{c}</option>)}
            </select>
          </div>
          <div>
            <label htmlFor="txn-type" className="block text-sm font-medium text-gray-700 mb-1">Type</label>
            <select
              id="txn-type"
              {...register('type')}
              className="w-full border border-gray-300 rounded-md px-3 py-2 text-sm"
            >
              {allowedTypes.map((t) => <option key={t.value} value={t.value}>{t.label}</option>)}
            </select>
          </div>
          <div>
            <label htmlFor="txn-amount" className="block text-sm font-medium text-gray-700 mb-1">Amount</label>
            <input
              id="txn-amount"
              {...register('amount', { valueAsNumber: true })}
              type="number"
              step="0.01"
              className="w-full border border-gray-300 rounded-md px-3 py-2 text-sm"
            />
            {errors.amount && <p className="mt-1 text-xs text-red-500">{errors.amount.message}</p>}
          </div>
          <div>
            <label htmlFor="txn-reference" className="block text-sm font-medium text-gray-700 mb-1">Reference</label>
            <input
              id="txn-reference"
              {...register('reference')}
              className="w-full border border-gray-300 rounded-md px-3 py-2 text-sm"
            />
          </div>
          <div className="col-span-2">
            <label htmlFor="txn-description" className="block text-sm font-medium text-gray-700 mb-1">Description</label>
            <input
              id="txn-description"
              {...register('description')}
              className="w-full border border-gray-300 rounded-md px-3 py-2 text-sm"
            />
          </div>
          {mutation.isError && (
            <p role="alert" className="col-span-2 text-xs text-red-500">
              {apiErrorMessage(mutation.error, 'The transaction was not posted.')}
            </p>
          )}
          <div className="col-span-2">
            <button
              type="submit"
              disabled={mutation.isPending}
              className="bg-blue-600 text-white px-4 py-2 rounded-md text-sm font-medium hover:bg-blue-700 disabled:opacity-50"
            >
              {mutation.isPending ? 'Processing...' : 'Post Transaction'}
            </button>
          </div>
        </form>
      </div>
      )}

      {/* Transaction history */}
      <div className="bg-white rounded-lg shadow overflow-hidden">
        <table className="w-full text-sm">
          <thead className="bg-gray-50 border-b border-gray-200">
            <tr>
              <th className="px-4 py-3 text-left font-medium text-gray-600">Date</th>
              <th className="px-4 py-3 text-left font-medium text-gray-600">Code</th>
              <th className="px-4 py-3 text-left font-medium text-gray-600">Type</th>
              <th className="px-4 py-3 text-right font-medium text-gray-600">Amount</th>
              <th className="px-4 py-3 text-right font-medium text-gray-600">Balance After</th>
              <th className="px-4 py-3 text-left font-medium text-gray-600">Description</th>
              <th className="px-4 py-3 text-left font-medium text-gray-600">Reference</th>
              <th className="px-4 py-3 text-center font-medium text-gray-600">Verified</th>
            </tr>
          </thead>
          <tbody className="divide-y divide-gray-100">
            {transactions?.items.map((t) => (
              <tr key={t.id} className="hover:bg-gray-50">
                <td className="px-4 py-3 text-gray-500">
                  {format(new Date(t.transactionDate), 'PP p')}
                </td>
                <td className="px-4 py-3">
                  <span
                    className={`px-2 py-0.5 rounded text-xs font-medium ${
                      t.code === 'Credit'
                        ? 'bg-green-100 text-green-800'
                        : 'bg-red-100 text-red-700'
                    }`}
                  >
                    {t.code}
                  </span>
                </td>
                <td className="px-4 py-3 text-gray-700">{t.type}</td>
                <td className="px-4 py-3 text-right font-medium">${t.amount.toFixed(2)}</td>
                <td className="px-4 py-3 text-right text-gray-700">
                  ${t.balanceAfter.toFixed(2)}
                </td>
                <td className="px-4 py-3 text-gray-500">{t.description ?? '—'}</td>
                <td className="px-4 py-3 text-gray-500">{t.reference ?? '—'}</td>
                <td className="px-4 py-3 text-center">
                  {t.isVerified ? (
                    <span className="text-green-600 font-medium text-xs">Yes</span>
                  ) : (
                    <span className="text-gray-400 text-xs">No</span>
                  )}
                </td>
              </tr>
            ))}
            {!transactions?.items.length && (
              <tr>
                <td colSpan={8} className="px-4 py-6 text-center text-gray-400 text-sm">
                  No transactions found.
                </td>
              </tr>
            )}
          </tbody>
        </table>
      </div>
    </div>
  );
}
