import { Autocomplete, TextField } from '@mui/material';
import { useState } from 'react';
import { useProductSearch } from './commands';
import type { ProductRef } from './stockCommandForm';

/**
 * Choose a product by typing part of its SKU or name; the server searches (products are paged, decision 5a). Inactive
 * products are listed and marked: their remaining stock can still be issued or moved.
 */
export function ProductPicker({
  value,
  onChange,
  error,
  disabled,
}: {
  value: ProductRef | null;
  onChange: (product: ProductRef | null) => void;
  error?: string | undefined;
  disabled?: boolean;
}) {
  const [text, setText] = useState('');
  // Only what the person types is searched. Choosing an option (or a pre-filled value) also writes the option's label
  // into the box ("LAP-001 · Laptop"); searching for that would be a wasted request on every pick (ISSUE-048).
  const [query, setQuery] = useState('');
  const search = useProductSearch(query);
  const options: ProductRef[] = (search.data ?? []).map((p) => ({
    id: p.id,
    sku: p.sku,
    name: p.name,
    unitOfMeasureCode: p.unitOfMeasureCode,
    isActive: p.isActive,
  }));

  return (
    <Autocomplete
      value={value}
      onChange={(_event, next) => {
        onChange(next);
      }}
      inputValue={text}
      onInputChange={(_event, next, reason) => {
        setText(next);
        setQuery(reason === 'input' ? next : '');
      }}
      options={value && !options.some((o) => o.id === value.id) ? [value, ...options] : options}
      filterOptions={(all) => all} // the server already filtered
      getOptionLabel={(p) => `${p.sku} · ${p.name}${p.isActive ? '' : ' (inactive)'}`}
      isOptionEqualToValue={(a, b) => a.id === b.id}
      loading={search.isFetching}
      noOptionsText={query.trim().length < 2 ? 'Type at least 2 characters' : 'No matching products'}
      disabled={disabled ?? false}
      renderInput={(params) => (
        <TextField {...params} label="Product" required error={error !== undefined} helperText={error} />
      )}
    />
  );
}
