-- Exercise real unsaved edits in one editor and language server session.
local function main()
  vim.cmd('edit Edit.cs')
  local buf = vim.api.nvim_get_current_buf()
  local root = vim.fn.getcwd()
  local id = assert(vim.lsp.start({
    name = 'roslyn', cmd = { 'roslyn-language-server', '--stdio', '--logLevel', 'Information', '--extensionLogDirectory', root .. '/obj' },
    on_init = function(client)
      client:notify('solution/open', { solution = vim.uri_from_fname(root .. '/Editor.sln') })
    end,
    handlers = { ['workspace/projectInitializationComplete'] = function()
      vim.g.projectReady = true
    end },
    root_dir = root,

  }))
  local client = assert(vim.lsp.get_client_by_id(id))
  assert(vim.wait(60000, function() return client.initialized end, 100))
  vim.wait(25000, function() return vim.g.projectReady end, 100)
  local original = vim.api.nvim_buf_get_lines(buf, 2, 3, false)[1]
  for _, edit in ipairs({'int[] Values', 'decimal Amount', 'int[] Values', 'long Tax'}) do
    vim.api.nvim_buf_set_lines(buf, 2, 3, false, {original:gsub('int Id', 'int Id, ' .. edit) .. ''})
    local bad = edit:find('Values') ~= nil
    local found = {}
    local changed = vim.wait(35000, function()
      vim.lsp.buf_request(buf, 'textDocument/diagnostic', { textDocument = vim.lsp.util.make_text_document_params(buf) })
      found = {}
      for _, d in ipairs(vim.diagnostic.get(buf, {severity=vim.diagnostic.severity.ERROR})) do
        found[tostring(d.code)] = true
      end
      if bad then return found.CS0311 or found.INTERN001 end
      return next(found) == nil
    end, 600)
    print(edit, vim.inspect(found))
    assert(changed, "model edit did not reach its expected state")
  end
  client:stop()
end
local ok, err = pcall(main)
if not ok then print(err); vim.cmd('cquit 1') end
vim.cmd('qa!')
